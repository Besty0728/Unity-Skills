using UnityEngine;
using UnityEditor;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UnitySkills
{
    /// <summary>
    /// Consolidated Asset management skill (<c>asset</c>, v3.5.0): find, get_info, import, move, copy,
    /// rename, delete, create_folder, refresh, labels, and dependencies.
    /// Write actions support batching via an <c>items</c> JSON array.
    /// </summary>
    public static class AssetSkills
    {
        private const int MaxListedScriptChanges = 20;

        internal static Action RefreshOverrideForTests;

        private static readonly string[] ValidActions =
        {
            "find", "get_info", "import", "move", "copy", "rename",
            "delete", "create_folder", "refresh", "labels", "dependencies"
        };

        #region Consolidated Skill Entry Point

        [UnitySkill("asset",
            "Manage project assets via action (find, get_info, import, move, copy, rename, delete, create_folder, refresh, labels, dependencies). Write actions support batch execution via an items JSON array.",
            Category = SkillCategory.Asset,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete | SkillOperation.Execute,
            Tags = new[] { "asset", "import", "move", "copy", "rename", "delete", "folder", "refresh", "labels", "dependencies", "find" },
            Outputs = new[] { "count", "totalFound", "assets", "path", "name", "type", "guid", "labels", "imported", "from", "to", "original", "copy", "deleted", "message", "compileTriggered", "compileDeferredByPlayMode", "nextAction", "dependencies" },
            TracksWorkflow = true,
            MutatesAssets = true,
            RiskLevel = "medium")]
        [SkillAction("find",
            "Find assets by Unity FindAssets filter, optional assetType, folder, or texture dimension range (minSize/maxSize in pixels). Texture2D searches include the visible texture's name and dimensions, including when it is a sub-asset.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "searchFilter", "assetType", "folder", "minSize", "maxSize", "limit" },
            Outputs = new[] { "count", "totalFound", "assets" })]
        [SkillAction("get_info",
            "Get detailed metadata about the main asset, including texture or audio details. Pass assetType: Texture2D to read the visible texture at the path, including a Texture2D sub-asset.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "assetPath", "assetType" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "path", "name", "type", "guid", "labels" })]
        [SkillAction("import",
            "Import one or more files from external filesystem paths into Assets/ (supports items batch of {sourcePath, destinationPath}).",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "high",
            Params = new[] { "sourcePath", "destinationPath", "items" },
            RequiredParams = new[] { "sourcePath", "destinationPath" },
            Outputs = new[] { "imported" })]
        [SkillAction("move",
            "Move or rename one or more assets (supports items batch of {sourcePath, destinationPath}).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "medium",
            Params = new[] { "sourcePath", "destinationPath", "items" },
            RequiredParams = new[] { "sourcePath", "destinationPath" },
            Outputs = new[] { "from", "to" })]
        [SkillAction("copy",
            "Duplicate or copy an asset to a unique sibling path (or explicit destinationPath). Supports items batch of {assetPath, destinationPath?}.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "assetPath", "destinationPath", "items" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "original", "copy" })]
        [SkillAction("rename",
            "Rename an asset in place within its folder (preserves file extension when omitted). Supports items batch of {assetPath, newName}.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "medium",
            Params = new[] { "assetPath", "newName", "items" },
            RequiredParams = new[] { "assetPath", "newName" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "from", "to", "newName" })]
        [SkillAction("delete",
            "Delete one or more assets to trash with workflow rollback snapshot (NeverInSemi; supports items batch of {assetPath} or {path}).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "high",
            Params = new[] { "assetPath", "path", "items" },
            Outputs = new[] { "deleted" })]
        [SkillAction("create_folder",
            "Create one or more folders under Assets/ (parent must exist; supports items batch of {folderPath}).",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "folderPath", "items" },
            RequiredParams = new[] { "folderPath" },
            Outputs = new[] { "path", "guid" })]
        [SkillAction("refresh",
            "Refresh the Asset Database so Unity imports files changed outside the Editor. Pass forceRecompile=true to request an incremental script compilation even when no changed script asset was detected. When script compilation is needed, returns compileTriggered:true with jobId and waitUrl (/jobs/<jobId>?wait=90).",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto, RiskLevel = "low",
            Params = new[] { "forceRecompile" },
            Outputs = new[] { "message", "compileTriggered", "jobId", "waitUrl", "compileDeferredByPlayMode", "nextAction" })]
        [SkillAction("get_labels", "Read the current labels on the given Unity asset.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "assetPath" }, RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" }, Outputs = new[] { "assetPath", "labels" })]
        [SkillAction("labels",
            "Read or set Unity asset labels. Omit labels to read current labels; pass comma-separated labels (or empty string to clear) to update. Supports items batch of {assetPath, labels}.",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "assetPath", "labels", "items" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "labels" })]
        [SkillAction("dependencies",
            "List asset dependencies via AssetDatabase.GetDependencies (recursive by default).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "assetPath", "recursive", "limit" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "totalCount", "count", "dependencies" })]
        public static object ManageAsset(
            [SkillParam("Action to perform: find, get_info, import, move, copy, rename, delete, create_folder, refresh, get_labels, labels, or dependencies.")]
            string action,
            [SkillParam("Project asset path under Assets/ (e.g. Assets/Materials/Red.mat).")]
            string assetPath = null,
            [SkillParam("Alias for assetPath on delete.")]
            string path = null,
            [SkillParam("Source filesystem path (import: any real path, absolute or project-relative) or project asset path (move).")]
            string sourcePath = null,
            [SkillParam("Destination project path under Assets/ (import, move, optional copy target).")]
            string destinationPath = null,
            [SkillParam("New asset name without directory separators for rename.")]
            string newName = null,
            [SkillParam("Project folder path starting with Assets/ (forward slashes), e.g. Assets/Art/Models. Parent must already exist.")]
            string folderPath = null,
            [SkillParam("Unity FindAssets syntax: name substrings and/or 't:Type' (e.g. t:Material), 'l:Label'; spaces act as AND.")]
            string searchFilter = "",
            [SkillParam("For find: Unity type filter (e.g. Texture2D, Model, Material, AudioClip, Prefab). For get_info: Texture2D selects the visible texture at the asset path; omit for the main asset.")]
            string assetType = null,
            [SkillParam("Optional folder scope under Assets/ for find.")]
            string folder = null,
            [SkillParam("Minimum texture max-dimension in pixels for find (implies Texture2D filtering when no assetType/searchFilter is set).")]
            int? minSize = null,
            [SkillParam("Maximum texture max-dimension in pixels for find (implies Texture2D filtering when no assetType/searchFilter is set).")]
            int? maxSize = null,
            [SkillParam("Comma-separated asset labels to write on action='labels' (omit to read; empty string clears all labels).")]
            string labels = null,
            [SkillParam("Include transitive dependencies on action='dependencies' (default true).")]
            bool recursive = true,
            [SkillParam("Maximum number of results returned (default 50 for find; default 200 for dependencies).")]
            int? limit = null,
            [SkillParam("JSON array of per-item objects for batch execution on import, move, copy, rename, delete, create_folder, and labels.")]
            string items = null,
            [SkillParam("For action='refresh', request an incremental script compilation even when no changed script asset is detected.")]
            bool forceRecompile = false)
        {
            if (Validate.Required(action, "action") is object actionErr) return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "find":
                    return FindAssets(searchFilter, assetType, folder, minSize, maxSize, limit ?? 50);
                case "get_info":
                    return GetAssetInfo(assetPath, assetType);
                case "import":
                    return !string.IsNullOrEmpty(items)
                        ? ImportBatch(items)
                        : ImportSingle(sourcePath, destinationPath);
                case "move":
                    return !string.IsNullOrEmpty(items)
                        ? MoveBatch(items)
                        : MoveSingle(sourcePath, destinationPath);
                case "copy":
                    return !string.IsNullOrEmpty(items)
                        ? CopyBatch(items)
                        : CopySingle(assetPath, destinationPath);
                case "rename":
                    return !string.IsNullOrEmpty(items)
                        ? RenameBatch(items)
                        : RenameSingle(assetPath, newName);
                case "delete":
                    return !string.IsNullOrEmpty(items)
                        ? DeleteBatch(items)
                        : DeleteSingle(assetPath ?? path);
                case "create_folder":
                    return !string.IsNullOrEmpty(items)
                        ? CreateFolderBatch(items)
                        : CreateFolderSingle(folderPath);
                case "refresh":
                    return RefreshDatabase(forceRecompile);
                case "get_labels":
                    return LabelsSingle(assetPath, null);
                case "labels":
                    return !string.IsNullOrEmpty(items)
                        ? LabelsBatch(items)
                        : LabelsSingle(assetPath, labels);
                case "dependencies":
                    return GetDependencies(assetPath, recursive, limit ?? 200);
                default:
                    return new
                    {
                        error = $"Unknown asset action '{action}'. Valid actions: {string.Join(", ", ValidActions)}.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "action",
                        validValues = ValidActions
                    };
            }
        }

        #endregion

        #region Action: find & get_info & dependencies

        private static object FindAssets(string searchFilter, string assetType, string folder, int? minSize, int? maxSize, int limit)
        {
            if (limit < 1)
                return new { error = "limit must be positive", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "limit" };

            string[] searchFolders = null;
            if (!string.IsNullOrEmpty(folder))
            {
                if (Validate.SafePath(folder, "folder") is object folderErr) return folderErr;
                var normalizedFolder = folder.Replace('\\', '/').TrimEnd('/');
                if (!AssetDatabase.IsValidFolder(normalizedFolder))
                    return new { error = $"Folder not found: {normalizedFolder}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
                searchFolders = new[] { normalizedFolder };
            }

            bool sizeFilterActive = minSize.HasValue || maxSize.HasValue;
            var filterParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(assetType))
            {
                var trimmedType = assetType.Trim();
                filterParts.Add(trimmedType.StartsWith("t:", StringComparison.OrdinalIgnoreCase) ? trimmedType : "t:" + trimmedType);
            }
            else if (sizeFilterActive && (string.IsNullOrWhiteSpace(searchFilter) || searchFilter.IndexOf("t:", StringComparison.OrdinalIgnoreCase) < 0))
            {
                filterParts.Add("t:Texture2D");
            }
            if (!string.IsNullOrWhiteSpace(searchFilter))
                filterParts.Add(searchFilter.Trim());

            var effectiveFilter = string.Join(" ", filterParts);
            var textureFilterActive = !sizeFilterActive && effectiveFilter.Length > 0 && effectiveFilter
                .Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
                .Any(part => string.Equals(part, "t:Texture2D", StringComparison.OrdinalIgnoreCase));
            var guids = searchFolders != null
                ? AssetDatabase.FindAssets(effectiveFilter, searchFolders)
                : AssetDatabase.FindAssets(effectiveFilter);

            var results = new List<object>();
            int totalMatched = 0;
            int minDim = minSize ?? 0;
            int maxDim = maxSize ?? int.MaxValue;

            foreach (var guid in guids)
            {
                var assetPath = AssetDatabase.GUIDToAssetPath(guid);
                if (sizeFilterActive)
                {
                    var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                    if (tex == null) continue;
                    int dim = Mathf.Max(tex.width, tex.height);
                    if (dim < minDim || dim > maxDim) continue;
                    totalMatched++;
                    if (results.Count < limit)
                        results.Add(new { path = assetPath, name = tex.name, type = nameof(Texture2D), width = tex.width, height = tex.height });
                }
                else
                {
                    totalMatched++;
                    if (results.Count >= limit) continue;
                    UnityEngine.Object asset = textureFilterActive ? AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath) : null;
                    if (asset == null) asset = AssetDatabase.LoadMainAssetAtPath(assetPath);
                    if (asset is Texture2D tex)
                    {
                        results.Add(new { path = assetPath, name = tex.name, type = nameof(Texture2D), width = tex.width, height = tex.height });
                    }
                    else
                    {
                        results.Add(new
                        {
                            path = assetPath,
                            name = asset != null ? asset.name : Path.GetFileNameWithoutExtension(assetPath),
                            type = asset?.GetType().Name
                        });
                    }
                }
            }

            return new
            {
                success = true,
                count = results.Count,
                totalFound = totalMatched,
                truncated = totalMatched > results.Count,
                assets = results
            };
        }

        private static object GetAssetInfo(string assetPath, string assetType)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;

            var requestedType = assetType?.Trim();
            var selectTexture = !string.IsNullOrEmpty(requestedType);
            if (selectTexture &&
                !string.Equals(requestedType, nameof(Texture2D), StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(requestedType, "t:Texture2D", StringComparison.OrdinalIgnoreCase))
                return SkillErrorResponse.Build(SkillErrorCode.SemanticInvalid,
                    "assetType must be Texture2D for get_info. Omit it to read the main asset.",
                    details: new { parameter = "assetType", validValues = new[] { nameof(Texture2D) } },
                    retryStrategy: SkillErrorResponse.RetryFixAndRetry);

            var asset = selectTexture ? AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath) : AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (asset == null)
                return new { error = $"{(selectTexture ? "Visible Texture2D" : "Asset")} not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var labelAsset = asset;
            if (selectTexture && AssetDatabase.IsSubAsset(asset))
                labelAsset = AssetDatabase.LoadMainAssetAtPath(assetPath) ?? asset;

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["path"] = assetPath,
                ["name"] = asset.name,
                ["type"] = asset.GetType().Name,
                ["guid"] = AssetDatabase.AssetPathToGUID(assetPath),
                ["labels"] = AssetDatabase.GetLabels(labelAsset)
            };

            if (asset is Texture2D tex)
            {
                long memSize = UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(tex);
                result["width"] = tex.width;
                result["height"] = tex.height;
                result["format"] = tex.format.ToString();
                result["mipmapCount"] = tex.mipmapCount;
                result["isReadable"] = tex.isReadable;
                result["filterMode"] = tex.filterMode.ToString();
                result["wrapMode"] = tex.wrapMode.ToString();
                result["memorySizeKB"] = memSize / 1024f;
            }
            else if (asset is AudioClip clip)
            {
                result["length"] = clip.length;
                result["channels"] = clip.channels;
                result["frequency"] = clip.frequency;
                result["samples"] = clip.samples;
                result["loadType"] = clip.loadType.ToString();
                result["ambisonic"] = clip.ambisonic;
            }

            return result;
        }

        private static object GetDependencies(string assetPath, bool recursive, int limit)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;
            if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;
            if (limit < 1)
                return new { error = "limit must be positive", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "limit" };
            if (!SkillsCommon.PathExists(assetPath))
                return new { error = $"Asset not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var allDeps = AssetDatabase.GetDependencies(assetPath, recursive)
                .Where(d => !string.Equals(d, assetPath, StringComparison.OrdinalIgnoreCase))
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var slice = allDeps.Take(limit).Select(dep =>
            {
                var mainType = AssetDatabase.GetMainAssetTypeAtPath(dep);
                return new { path = dep, type = mainType != null ? mainType.Name : null };
            }).ToArray();

            return new
            {
                success = true,
                assetPath,
                recursive,
                totalCount = allDeps.Length,
                count = slice.Length,
                truncated = allDeps.Length > slice.Length,
                dependencies = slice
            };
        }

        #endregion

        #region Action: import

        private static object ImportSingle(string sourcePath, string destinationPath)
        {
            if (Validate.Required(sourcePath, "sourcePath") is object sourceErr) return sourceErr;
            if (Validate.Required(destinationPath, "destinationPath") is object destErr) return destErr;
            bool isDir = Directory.Exists(sourcePath);
            if (!File.Exists(sourcePath) && !isDir)
                return new { error = $"Source not found: {sourcePath}" };
            if (isDir)
                return new { error = $"Source path must be a file, not a directory: {sourcePath}" };
            if (Validate.SafePath(destinationPath, "destinationPath") is object err) return err;

            var dir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            // Back up the existing asset before overwriting, so the old content can be restored on undo.
            bool overwriting = File.Exists(destinationPath);
            if (overwriting)
            {
                var existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(destinationPath);
                if (existing != null) WorkflowManager.SnapshotObject(existing);
            }

            File.Copy(sourcePath, destinationPath, true);
            AssetDatabase.ImportAsset(destinationPath);
            EditorBackgroundKeepAlive.PulseMainThread();

            if (!overwriting)
            {
                var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(destinationPath);
                if (asset != null) WorkflowManager.SnapshotCreatedAsset(asset);
            }

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["imported"] = destinationPath
            };

            AttachAssetAvailabilityNotice(result, destinationPath,
                $"Imported script-domain asset: {destinationPath}. Unity may briefly reload the script domain.",
                $"Asset import completed: {destinationPath}. Unity may still be refreshing assets.");

            return result;
        }

        private static object ImportBatch(string items)
        {
            return BatchExecutor.Execute<BatchImportItem>(items, item =>
            {
                if (Validate.Required(item.sourcePath, "sourcePath") is object srcReq) return srcReq;
                if (Validate.Required(item.destinationPath, "destinationPath") is object dstReq) return dstReq;
                if (Validate.SafePath(item.destinationPath, "destinationPath") is object dstErr) return dstErr;
                if (Directory.Exists(item.sourcePath))
                    return new { error = $"Source path must be a file, not a directory: {item.sourcePath}", target = item.sourcePath };
                if (!File.Exists(item.sourcePath))
                    return new { error = "Source file not found", target = item.sourcePath };

                var dir = Path.GetDirectoryName(item.destinationPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                bool overwriting = File.Exists(item.destinationPath);
                if (overwriting)
                {
                    var existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(item.destinationPath);
                    if (existing != null) WorkflowManager.SnapshotObject(existing);
                }

                File.Copy(item.sourcePath, item.destinationPath, true);
                AssetDatabase.ImportAsset(item.destinationPath);

                if (!overwriting)
                {
                    var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(item.destinationPath);
                    if (asset != null) WorkflowManager.SnapshotCreatedAsset(asset);
                }

                return new
                {
                    target = item.destinationPath,
                    imported = item.destinationPath,
                    success = true,
                    serverAvailability = BuildAvailabilityNotice(item.destinationPath,
                        $"Imported script-domain asset: {item.destinationPath}. Unity may briefly reload the script domain.",
                        $"Asset import completed: {item.destinationPath}. Unity may still be refreshing assets.")
                };
            }, item => item.destinationPath ?? item.sourcePath,
            setup: () => AssetDatabase.StartAssetEditing(),
            teardown: FinishBatchEdit);
        }

        private class BatchImportItem
        {
            public string sourcePath;
            public string destinationPath;
        }

        #endregion

        #region Action: move, copy, rename, delete

        private static object MoveSingle(string sourcePath, string destinationPath)
        {
            if (Validate.Required(sourcePath, "sourcePath") is object srcReq) return srcReq;
            if (Validate.Required(destinationPath, "destinationPath") is object dstReq) return dstReq;
            if (Validate.SafePath(sourcePath, "sourcePath") is object err1) return err1;
            if (Validate.SafePath(destinationPath, "destinationPath") is object err2) return err2;

            WorkflowManager.SnapshotAssetMove(sourcePath, destinationPath);

            var error = AssetDatabase.MoveAsset(sourcePath, destinationPath);
            if (!string.IsNullOrEmpty(error))
                return new { error };

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["from"] = sourcePath,
                ["to"] = destinationPath
            };

            AttachMoveAvailabilityNotice(result, sourcePath, destinationPath,
                $"Moved script-domain asset: {sourcePath} -> {destinationPath}. Unity may briefly reload the script domain.",
                $"Asset move completed: {destinationPath}. Unity may still be refreshing assets.");

            return result;
        }

        private static object MoveBatch(string items)
        {
            return BatchExecutor.Execute<BatchMoveItem>(items, item =>
            {
                if (Validate.Required(item.sourcePath, "sourcePath") is object srcReq) return srcReq;
                if (Validate.Required(item.destinationPath, "destinationPath") is object dstReq) return dstReq;
                if (Validate.SafePath(item.sourcePath, "sourcePath") is object srcErr) return srcErr;
                if (Validate.SafePath(item.destinationPath, "destinationPath") is object dstErr) return dstErr;

                WorkflowManager.SnapshotAssetMove(item.sourcePath, item.destinationPath);

                string error = AssetDatabase.MoveAsset(item.sourcePath, item.destinationPath);
                if (!string.IsNullOrEmpty(error))
                    return new { error, target = item.sourcePath };

                return new
                {
                    target = item.sourcePath,
                    success = true,
                    from = item.sourcePath,
                    to = item.destinationPath,
                    serverAvailability = BuildMoveAvailabilityNotice(item.sourcePath, item.destinationPath,
                        $"Moved script-domain asset: {item.sourcePath} -> {item.destinationPath}. Unity may briefly reload the script domain.",
                        $"Asset move completed: {item.destinationPath}. Unity may still be refreshing assets.")
                };
            }, item => item.sourcePath ?? item.destinationPath,
            setup: () => AssetDatabase.StartAssetEditing(),
            teardown: FinishBatchEdit);
        }

        private class BatchMoveItem
        {
            public string sourcePath;
            public string destinationPath;
        }

        private static object CopySingle(string assetPath, string destinationPath)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;
            if (Validate.SafePath(assetPath, "assetPath") is object err) return err;

            string newPath;
            if (!string.IsNullOrWhiteSpace(destinationPath))
            {
                if (Validate.SafePath(destinationPath, "destinationPath") is object dstErr) return dstErr;
                newPath = destinationPath.Replace('\\', '/');
                RenderPipelineSkillsCommon.EnsureAssetFolderExists(newPath);
            }
            else
            {
                newPath = AssetDatabase.GenerateUniqueAssetPath(assetPath);
            }

            if (!AssetDatabase.CopyAsset(assetPath, newPath))
                return new
                {
                    error = $"Failed to copy asset (source may not exist or destination exists): {assetPath}",
                    errorCode = SkillErrorCode.TargetNotFound.ToWireString()
                };

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(newPath);
            if (asset != null) WorkflowManager.SnapshotCreatedAsset(asset);

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["original"] = assetPath,
                ["copy"] = newPath
            };

            AttachMoveAvailabilityNotice(result, assetPath, newPath,
                $"Duplicated script-domain asset: {assetPath} -> {newPath}. Unity may briefly reload the script domain.",
                $"Asset copy completed: {newPath}. Unity may still be refreshing assets.");

            return result;
        }

        private static object CopyBatch(string items)
        {
            return BatchExecutor.Execute<BatchCopyItem>(items, item =>
            {
                var result = CopySingle(item.assetPath, item.destinationPath);
                if (SkillResultHelper.TryGetError(result, out _))
                    return result;
                return result;
            }, item => item.assetPath,
            setup: () => AssetDatabase.StartAssetEditing(),
            teardown: FinishBatchEdit);
        }

        private class BatchCopyItem
        {
            public string assetPath;
            public string destinationPath;
        }

        private static object RenameSingle(string assetPath, string newName)
        {
            if (Validate.Required(assetPath, "assetPath") is object pathReq) return pathReq;
            if (Validate.Required(newName, "newName") is object nameReq) return nameReq;
            if (Validate.SafePath(assetPath, "assetPath") is object safeErr) return safeErr;

            if (newName.Contains("/") || newName.Contains("\\") || newName.Contains(".."))
                return new
                {
                    error = "newName must not contain path separators",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = "newName"
                };

            if (!SkillsCommon.PathExists(assetPath))
                return new { error = $"Asset not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var normalized = assetPath.Replace('\\', '/');
            var dir = Path.GetDirectoryName(normalized)?.Replace('\\', '/') ?? "Assets";
            var ext = Path.GetExtension(normalized);
            var targetFileName = string.IsNullOrEmpty(ext) || newName.EndsWith(ext, StringComparison.OrdinalIgnoreCase)
                ? newName
                : newName + ext;
            var newPath = $"{dir}/{targetFileName}";
            if (Validate.SafePath(newPath, "newName") is object newPathErr) return newPathErr;

            WorkflowManager.SnapshotAssetMove(normalized, newPath);

            var renameName = Path.GetFileNameWithoutExtension(targetFileName);
            var error = AssetDatabase.RenameAsset(normalized, renameName);
            if (!string.IsNullOrEmpty(error))
                return new { error };

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["from"] = normalized,
                ["to"] = newPath,
                ["newName"] = renameName
            };

            AttachMoveAvailabilityNotice(result, normalized, newPath,
                $"Renamed script-domain asset: {normalized} -> {newPath}. Unity may briefly reload the script domain.",
                $"Asset rename completed: {newPath}. Unity may still be refreshing assets.");

            return result;
        }

        private static object RenameBatch(string items)
        {
            return BatchExecutor.Execute<BatchRenameItem>(items, item => RenameSingle(item.assetPath, item.newName),
                item => item.assetPath,
                setup: () => AssetDatabase.StartAssetEditing(),
                teardown: () => { AssetDatabase.StopAssetEditing(); AssetDatabase.Refresh(); });
        }

        private class BatchRenameItem
        {
            public string assetPath;
            public string newName;
        }

        private static object DeleteSingle(string assetPath)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;
            if (Validate.SafePath(assetPath, "assetPath", isDelete: true) is object err) return err;
            if (!SkillsCommon.PathExists(assetPath))
                return new { error = $"Asset not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            // DeleteAssetToTrash backs the file (including .meta) into the content-addressed store
            // and records a Deleted snapshot on its own, so no explicit pre-snapshot is needed here.
            if (!WorkflowManager.DeleteAssetToTrash(assetPath))
                return new { error = $"Failed to delete asset: {assetPath}" };

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["deleted"] = assetPath
            };

            AttachAssetAvailabilityNotice(result, assetPath,
                $"Deleted script-domain asset: {assetPath}. Unity may briefly reload the script domain.",
                $"Asset deletion completed: {assetPath}. Unity may still be refreshing assets.");

            return result;
        }

        private static object DeleteBatch(string items)
        {
            return BatchExecutor.Execute<BatchDeleteItem>(items, item =>
            {
                var targetPath = item.assetPath ?? item.path;
                if (Validate.Required(targetPath, "assetPath") is object reqErr) return reqErr;
                if (Validate.SafePath(targetPath, "assetPath", isDelete: true) is object pathErr) return pathErr;
                if (!SkillsCommon.PathExists(targetPath))
                    return new { error = $"Asset not found: {targetPath}", target = targetPath, errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

                if (!WorkflowManager.DeleteAssetToTrash(targetPath))
                    return new { error = "Delete failed", target = targetPath };

                return new
                {
                    target = targetPath,
                    deleted = targetPath,
                    success = true,
                    serverAvailability = BuildAvailabilityNotice(targetPath,
                        $"Deleted script-domain asset: {targetPath}. Unity may briefly reload the script domain.",
                        $"Asset deletion completed: {targetPath}. Unity may still be refreshing assets.")
                };
            }, item => item.assetPath ?? item.path,
            setup: () => AssetDatabase.StartAssetEditing(),
            teardown: FinishBatchEdit);
        }

        private class BatchDeleteItem
        {
            public string assetPath;
            public string path;
        }

        #endregion

        #region Action: create_folder, refresh, labels

        private static object CreateFolderSingle(string folderPath)
        {
            if (Validate.Required(folderPath, "folderPath") is object reqErr) return reqErr;
            if (Validate.SafePath(folderPath, "folderPath") is object pathErr) return pathErr;
            if (Directory.Exists(folderPath))
                return new { error = "Folder already exists" };

            var parent = Path.GetDirectoryName(folderPath);
            var name = Path.GetFileName(folderPath);
            var guid = AssetDatabase.CreateFolder(parent, name);

            if (string.IsNullOrEmpty(guid))
                return new { error = $"Failed to create folder '{folderPath}'. The parent folder may not exist." };

            WorkflowManager.SnapshotCreatedFolder(folderPath);

            return new { success = true, path = folderPath, guid };
        }

        private static object CreateFolderBatch(string items)
        {
            return BatchExecutor.Execute<BatchFolderItem>(items, item =>
            {
                if (Validate.Required(item.folderPath, "folderPath") is object reqErr) return reqErr;
                if (Validate.SafePath(item.folderPath, "folderPath") is object pathErr) return pathErr;
                if (Directory.Exists(item.folderPath))
                    return new { error = "Folder already exists", target = item.folderPath };

                var parent = Path.GetDirectoryName(item.folderPath);
                var name = Path.GetFileName(item.folderPath);
                var guid = AssetDatabase.CreateFolder(parent, name);
                if (string.IsNullOrEmpty(guid))
                    return new { error = "Create folder failed (parent path may not exist)", target = item.folderPath };

                WorkflowManager.SnapshotCreatedFolder(item.folderPath);

                return new { target = item.folderPath, success = true, path = item.folderPath, guid };
            }, item => item.folderPath,
            setup: () => AssetDatabase.StartAssetEditing(),
            teardown: FinishBatchEdit);
        }

        private class BatchFolderItem
        {
            public string folderPath;
        }

        internal static object RefreshDatabase(bool forceRecompile = false)
        {
            long refreshStartedUtcTicks = DateTime.UtcNow.Ticks;
            int compilationStartsBefore = CompilationResultService.CompilationStartCount;
            long watcherSequence = ExternalScriptWatcherService.PendingSequence;
            string[] scriptChanges;
            using (var capture = ScriptDomainImportCapture.Begin())
            {
                if (RefreshOverrideForTests != null)
                    RefreshOverrideForTests();
                else
                    ScriptDomainRefreshDriver.RefreshAssets();
                scriptChanges = capture.Paths;
            }
            ExternalScriptWatcherService.ConsumeThrough(watcherSequence);
            EditorBackgroundKeepAlive.PulseMainThread();

            bool hasScriptChanges = scriptChanges.Length > 0;
            bool compilationRequested = ScriptDomainRefreshDriver.RequestCompilationIfNeeded(
                compilationStartsBefore, hasScriptChanges, forceRecompile);
            bool compileTriggered = scriptChanges.Length > 0 ||
                                    CompilationResultService.CompilationStartCount != compilationStartsBefore ||
                                    ServerAvailabilityHelper.IsCompilationInProgress() || forceRecompile || compilationRequested;

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["message"] = "Asset database refreshed",
                ["compileTriggered"] = compileTriggered
            };
            if (!compileTriggered)
                return result;

            var job = AsyncJobService.StartRefreshCompileJob(scriptChanges, refreshStartedUtcTicks,
                compilationStartsBefore: compilationStartsBefore,
                requireCompilation: hasScriptChanges || forceRecompile);
            result["status"] = "accepted";
            result["jobId"] = job.jobId;
            result["waitUrl"] = AsyncJobService.BuildWaitUrl(job.jobId);
            if (ScriptDomainRefreshDriver.TryGetCompileDeferralNotice(out string nextAction))
            {
                result["compileDeferredByPlayMode"] = true;
                result["nextAction"] = nextAction;
            }
            if (scriptChanges.Length > 0)
                result["scriptChanges"] = scriptChanges.Take(MaxListedScriptChanges).ToArray();
            if (scriptChanges.Length > MaxListedScriptChanges)
                result["scriptChangesTruncated"] = scriptChanges.Length - MaxListedScriptChanges;

            ServerAvailabilityHelper.AttachTransientUnavailableNotice(
                result,
                "AssetDatabase.Refresh may trigger a short asset refresh window. The REST server can be briefly unavailable if Unity starts recompiling scripts.",
                alwaysInclude: true);

            return result;
        }

        private static object LabelsSingle(string assetPath, string labels)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;
            var asset = AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (asset == null)
                return new { error = $"Asset not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            if (labels == null)
            {
                return new { success = true, assetPath, labels = AssetDatabase.GetLabels(asset) };
            }

            WorkflowManager.SnapshotObject(asset);
            var labelArray = labels.Split(',').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
            AssetDatabase.SetLabels(asset, labelArray);
            return new { success = true, assetPath, labels = labelArray };
        }

        private static object LabelsBatch(string items)
        {
            return BatchExecutor.Execute<BatchLabelsItem>(items, item =>
            {
                if (Validate.Required(item.assetPath, "assetPath") is object reqErr) return reqErr;
                var asset = AssetDatabase.LoadMainAssetAtPath(item.assetPath);
                if (asset == null)
                    return new { error = $"Asset not found: {item.assetPath}", target = item.assetPath };

                if (item.labels == null)
                    return new { target = item.assetPath, success = true, assetPath = item.assetPath, labels = AssetDatabase.GetLabels(asset) };

                WorkflowManager.SnapshotObject(asset);
                var labelArray = item.labels.Split(',').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                AssetDatabase.SetLabels(asset, labelArray);
                return new { target = item.assetPath, success = true, assetPath = item.assetPath, labels = labelArray };
            }, item => item.assetPath);
        }

        private class BatchLabelsItem
        {
            public string assetPath;
            public string labels;
        }

        #endregion

        #region Helpers

        private static void FinishBatchEdit()
        {
            AssetDatabase.StopAssetEditing();
            AssetDatabase.Refresh();
            EditorBackgroundKeepAlive.PulseMainThread();
        }

        private static void AttachAssetAvailabilityNotice(Dictionary<string, object> result, string assetPath, string scriptMsg, string genericMsg)
        {
            if (ServerAvailabilityHelper.AffectsScriptDomain(assetPath))
                ServerAvailabilityHelper.AttachTransientUnavailableNotice(result, scriptMsg, alwaysInclude: true);
            else
                ServerAvailabilityHelper.AttachTransientUnavailableNotice(result, genericMsg, alwaysInclude: false);
        }

        private static void AttachMoveAvailabilityNotice(Dictionary<string, object> result, string sourcePath, string destinationPath, string scriptMsg, string genericMsg)
        {
            if (ServerAvailabilityHelper.AffectsScriptDomain(sourcePath) || ServerAvailabilityHelper.AffectsScriptDomain(destinationPath))
                ServerAvailabilityHelper.AttachTransientUnavailableNotice(result, scriptMsg, alwaysInclude: true);
            else
                ServerAvailabilityHelper.AttachTransientUnavailableNotice(result, genericMsg, alwaysInclude: false);
        }

        private static object BuildAvailabilityNotice(string assetPath, string scriptMsg, string genericMsg)
        {
            return ServerAvailabilityHelper.AffectsScriptDomain(assetPath)
                ? ServerAvailabilityHelper.CreateTransientUnavailableNotice(scriptMsg, alwaysInclude: true)
                : ServerAvailabilityHelper.CreateTransientUnavailableNotice(genericMsg, alwaysInclude: false);
        }

        private static object BuildMoveAvailabilityNotice(string sourcePath, string destinationPath, string scriptMsg, string genericMsg)
        {
            return (ServerAvailabilityHelper.AffectsScriptDomain(sourcePath) || ServerAvailabilityHelper.AffectsScriptDomain(destinationPath))
                ? ServerAvailabilityHelper.CreateTransientUnavailableNotice(scriptMsg, alwaysInclude: true)
                : ServerAvailabilityHelper.CreateTransientUnavailableNotice(genericMsg, alwaysInclude: false);
        }

        #endregion
    }
}

// Producer:Betsy
