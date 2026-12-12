using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    public static partial class BatchSkills
    {
        private const int PreviewTtlSeconds = 3600;
        internal const int DefaultSampleLimit = 10;
        private static readonly Regex MultiWhitespaceRegex = new Regex(@"\s+", RegexOptions.Compiled);
        private static readonly Regex MultiUnderscoreRegex = new Regex(@"_+", RegexOptions.Compiled);

        internal const string QueryJsonNote = "JSON object, filters ANDed: name (substring), namePattern (.NET regex), path/parentPath (exact), underPath (descendants at any depth), entityId, instanceId, tag, layer, componentType, sceneName, active, isStatic, prefabSource, includeInactive (false), caseSensitive (false), limit (500; a cut shows as truncated + totalMatched in the response). name and namePattern ignore case unless caseSensitive:true; (?-i) inside a pattern works too. Unknown keys and an unresolvable tag/layer/componentType/namePattern are rejected; active:false implies includeInactive.";
        private const string MaterialPathNote = "Project path of a material asset, assigned as each Renderer's sharedMaterial.";

        [UnitySkill("batch_job", "Query targets, preview an edit and submit or retry a confirm-token batch job.",
            Category = SkillCategory.Workflow, Operation = SkillOperation.Query | SkillOperation.Analyze | SkillOperation.Execute,
            Tags = new[] { "batch", "preview", "query", "report", "retry" })]
        [SkillAction("query_objects", "Query GameObjects with unified batch filters. queryJson supports name/path/entityId/instanceId/tag/layer/active/componentType/sceneName/parentPath/underPath/prefabSource/includeInactive/limit.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "queryJson", "sampleLimit" },
            Outputs = new[] { "count", "totalMatched", "truncated", "objects", "summary" })]
        [SkillAction("query_components", "Query components with unified batch filters. Optional componentType narrows the result.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "queryJson", "componentType", "sampleLimit" },
            Outputs = new[] { "count", "totalMatched", "truncated", "objects", "summary" })]
        [SkillAction("query_assets", "Query project assets by type, path pattern, and labels.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "searchFilter", "folder", "typeFilter", "namePattern", "labelFilter", "maxResults", "caseSensitive" },
            Outputs = new[] { "count", "totalMatched", "truncated", "assets", "summary" })]
        [SkillAction("preview_rename", "Preview batch renaming. mode supports prefix/suffix/replace/regex_replace.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "queryJson", "mode", "prefix", "suffix", "search", "replacement", "regexPattern", "regexReplacement", "sampleLimit" },
            Outputs = new[] { "confirmToken", "targetCount", "totalMatched", "truncated", "sampleChanges", "riskLevel" })]
        [SkillAction("preview_set_property", "Preview setting a component property or field across queried targets.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "queryJson", "componentType", "propertyName", "value", "referencePath", "referenceName", "assetPath", "sampleLimit", "referenceEntityId" },
            RequiredParams = new[] { "componentType", "propertyName" },
            Outputs = new[] { "confirmToken", "targetCount", "totalMatched", "truncated", "sampleChanges", "riskLevel" })]
        [SkillAction("preview_replace_material", "Preview replacing Renderer materials across queried targets.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "queryJson", "materialPath", "sampleLimit" }, RequiredParams = new[] { "materialPath" },
            Outputs = new[] { "confirmToken", "targetCount", "totalMatched", "truncated", "sampleChanges", "riskLevel" })]
        [SkillAction("execute", "Execute a previously previewed batch operation by confirmToken. Large operations return a jobId.",
            Operation = SkillOperation.Execute, MutatesScene = true, MutatesAssets = true, SupportsDryRun = false,
            Params = new[] { "confirmToken", "runAsync", "chunkSize", "progressGranularity" },
            RequiredParams = new[] { "confirmToken" }, Outputs = new[] { "jobId", "reportId", "workflowId", "status" })]
        [SkillAction("report", "Get a batch execution report by reportId.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "reportId" },
            RequiredParams = new[] { "reportId" }, Outputs = new[] { "reportId", "totals", "items", "failureGroups" })]
        [SkillAction("report_list", "List recent batch reports.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "limit" },
            Outputs = new[] { "count", "reports" })]
        [SkillAction("retry_failed", "Re-run only the failed items from a previous batch execution report.",
            Operation = SkillOperation.Execute, MutatesScene = true, MutatesAssets = true,
            Params = new[] { "reportId", "runAsync", "chunkSize" }, RequiredParams = new[] { "reportId" },
            Outputs = new[] { "jobId", "retryCount", "originalReportId" })]
        public static object ManageBatchJob(string action,
            [SkillParam(QueryJsonNote)] string queryJson = null, int? sampleLimit = null, string componentType = null, string searchFilter = null,
            string folder = "Assets", [SkillParam("Asset type for FindAssets, 't:' prefix optional (Material, Prefab, Texture2D...).")] string typeFilter = null, [SkillParam("Regex matched against the file name without extension; ignores case unless caseSensitive=true ((?-i) inside the pattern works too).")] string namePattern = null, string labelFilter = null,
            int maxResults = 200, [SkillParam("true makes namePattern match case exactly.")] bool caseSensitive = false,
            [SkillParam("prefix | suffix | replace (search -> replacement, literal, case-sensitive) | regex_replace (regexPattern -> regexReplacement). Each mode requires its input (prefix / suffix / search / regexPattern); another mode is rejected.")] string mode = "prefix", string prefix = null,
            string suffix = null, string search = null, string replacement = null, string regexPattern = null,
            string regexReplacement = null, [SkillParam(ComponentSkills.PropertyNameNote)] string propertyName = null, [SkillParam(ComponentSkills.PropertyValueNote)] string value = null,
            string referencePath = null, string referenceName = null, [SkillParam(ComponentSkills.AssetReferenceNote)] string assetPath = null,
            [SkillParam("entityId of the scene object (or of the exact component) for a reference member; outranks referencePath and referenceName.")] string referenceEntityId = null, [SkillParam(MaterialPathNote)] string materialPath = null, [SkillParam("Token returned by a preview skill; single use, expires after 1 hour.")] string confirmToken = null,
            [SkillParam("true returns a jobId at once; false waits inline, but a preview with more items than chunkSize still runs as a job.")] bool runAsync = true, [SkillParam("Items per chunk, clamped to 1-200.")] int chunkSize = 100, int progressGranularity = 10, string reportId = null,
            int limit = 20)
        {
            switch (action?.ToLowerInvariant())
            {
                case "query_objects":
                    return BatchQueryGameObjects(queryJson, sampleLimit ?? 20);
                case "query_components":
                    return BatchQueryComponents(queryJson, componentType, sampleLimit ?? 20);
                case "query_assets":
                    return BatchQueryAssets(
                        searchFilter, folder, typeFilter, namePattern, labelFilter, maxResults, caseSensitive);
                case "preview_rename":
                    return BatchPreviewRename(
                        queryJson, mode, prefix, suffix, search, replacement, regexPattern, regexReplacement,
                        sampleLimit ?? DefaultSampleLimit);
                case "preview_set_property":
                    return BatchPreviewSetProperty(
                        queryJson, componentType, propertyName, value, referencePath, referenceName, assetPath,
                        sampleLimit ?? DefaultSampleLimit, referenceEntityId);
                case "preview_replace_material":
                    return BatchPreviewReplaceMaterial(queryJson, materialPath, sampleLimit ?? DefaultSampleLimit);
                case "execute":
                    return BatchExecute(confirmToken, runAsync, chunkSize, progressGranularity);
                case "report":
                    return BatchReportGet(reportId);
                case "report_list":
                    return BatchReportList(limit);
                case "retry_failed":
                    return BatchRetryFailed(reportId, runAsync, chunkSize);
                default:
                    return new { error = $"Unknown batch_job action: {action}." };
            }
        }

        [UnitySkill("job", "Inspect, list, wait for, or cancel persisted Editor jobs.",
            Category = SkillCategory.Workflow, Operation = SkillOperation.Query | SkillOperation.Execute,
            Tags = new[] { "job", "status", "async", "cancel", "logs" })]
        [SkillAction("status", "Get status for an asynchronous UnitySkills job. Built for repeated polling, so the job's full result payload is NOT inlined by default: resultAvailable says whether one exists and resultHint names the skill that returns it. Pass includeDetails=true to inline it as `details` (the pre-2.7 behaviour).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "jobId", "includeDetails" }, RequiredParams = new[] { "jobId" },
            Outputs = new[] { "jobId", "status", "progress", "currentStage", "resultAvailable", "resultHint" })]
        [SkillAction("progress", "Get fine-grained progress events for a UnitySkills job. Pass previous totalCount as offset for incremental polling.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "jobId", "offset" }, RequiredParams = new[] { "jobId" },
            Outputs = new[] { "jobId", "status", "totalCount", "offset", "events", "terminal" })]
        [SkillAction("logs", "Get structured logs for a UnitySkills job.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "jobId", "limit" }, RequiredParams = new[] { "jobId" }, Outputs = new[] { "jobId", "logs" })]
        [SkillAction("list", "List recent UnitySkills jobs.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "limit" },
            Outputs = new[] { "count", "jobs" })]
        [SkillAction("wait", "Wait for a UnitySkills job to finish or until timeoutMs elapses (clamped to [0, 2000]ms — this blocks the Unity main thread, so longer waits are not allowed). For job kinds that advance via Unity's own engine loop (compile/package/test/playmode/play_capture/build_player), blocking cannot help them progress, so this returns the current snapshot immediately with waitNotSupported=true instead of spinning — poll GET /jobs/{id} or subscribe to GET /events instead. Job requests use the main-thread queue; event long-polling does not. The job's full result payload is NOT inlined by default: resultAvailable says whether one exists and resultHint names the skill that returns it. Pass includeDetails=true to inline it as `details` (the pre-2.7 behaviour).",
            Operation = SkillOperation.Execute, Params = new[] { "jobId", "timeoutMs", "includeDetails" },
            RequiredParams = new[] { "jobId" },
            Outputs = new[] { "jobId", "status", "reportId", "waitNotSupported", "terminal", "resultAvailable", "resultHint" })]
        [SkillAction("cancel", "Cancel a UnitySkills job if the job supports cancellation.",
            Operation = SkillOperation.Execute, Params = new[] { "jobId" }, RequiredParams = new[] { "jobId" },
            Outputs = new[] { "jobId", "status" })]
        public static object ManageJob(string action,
            string jobId = null, bool includeDetails = false, int offset = 0, int? limit = null, int timeoutMs = 2000)
        {
            switch (action?.ToLowerInvariant())
            {
                case "status":
                    return JobStatus(jobId, includeDetails);
                case "progress":
                    return JobProgress(jobId, offset);
                case "logs":
                    return JobLogs(jobId, limit ?? 100);
                case "list":
                    return JobList(limit ?? 20);
                case "wait":
                    return JobWait(jobId, timeoutMs, includeDetails);
                case "cancel":
                    return JobCancel(jobId);
                default:
                    return new { error = $"Unknown job action: {action}." };
            }
        }

        public static object BatchQueryGameObjects(string queryJson = null, int sampleLimit = 20)
        {
            if (!TryParseQuery(queryJson, out var query, out var notes, out var queryError))
                return queryError;
            List<GameObject> targets;
            int totalMatched;
            try { targets = QueryTargets(query, out totalMatched); }
            catch (QueryRejectedException ex) { return ex.Payload; }
            var objects = targets.Take(Math.Max(1, sampleLimit)).Select(BuildTargetInfo).ToArray();
            var response = new Dictionary<string, object>
            {
                ["success"] = true,
                ["count"] = targets.Count,
                ["totalMatched"] = totalMatched,
                ["truncated"] = totalMatched > targets.Count,
                ["summary"] = MatchSummary(targets.Count, totalMatched, query.limit, "GameObjects"),
                ["query"] = query,
                ["objects"] = objects
            };
            if (notes.Count > 0)
                response["warnings"] = notes;
            return response;
        }

        public static object BatchQueryComponents(string queryJson = null, string componentType = null, int sampleLimit = 20)
        {
            if (!TryParseQuery(queryJson, out var query, out var notes, out var queryError, componentTypeOverride: componentType))
                return queryError;

            List<GameObject> targets;
            int totalMatched;
            try { targets = QueryTargets(query, out totalMatched); }
            catch (QueryRejectedException ex) { return ex.Payload; }
            var objects = targets.Take(Math.Max(1, sampleLimit)).Select(go => new
            {
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetCachedPath(go),
                components = go.GetComponents<Component>().Where(component => component != null).Select(component => component.GetType().Name).ToArray()
            }).ToArray();

            var response = new Dictionary<string, object>
            {
                ["success"] = true,
                ["count"] = targets.Count,
                ["totalMatched"] = totalMatched,
                ["truncated"] = totalMatched > targets.Count,
                ["summary"] = MatchSummary(targets.Count, totalMatched, query.limit, "objects with component filters"),
                ["query"] = query,
                ["objects"] = objects
            };
            if (notes.Count > 0)
                response["warnings"] = notes;
            return response;
        }

        // The original "Matched N <what>." sentence stays as is until queryJson.limit cut the list.
        private static string MatchSummary(int count, int totalMatched, int limit, string what) =>
            totalMatched > count
                ? $"Matched {count} of {totalMatched} {what} (queryJson.limit {limit} reached; raise it to see the rest)."
                : $"Matched {count} {what}.";

        public static object BatchQueryAssets(
            string searchFilter = null,
            string folder = "Assets",
            string typeFilter = null,
            string namePattern = null,
            string labelFilter = null,
            int maxResults = 200,
            bool caseSensitive = false)
        {
            var filterParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(searchFilter))
                filterParts.Add(searchFilter);
            if (!string.IsNullOrWhiteSpace(typeFilter))
                filterParts.Add(typeFilter.StartsWith("t:") ? typeFilter : $"t:{typeFilter}");
            if (!string.IsNullOrWhiteSpace(labelFilter))
                filterParts.Add(labelFilter.StartsWith("l:") ? labelFilter : $"l:{labelFilter}");

            var filter = string.Join(" ", filterParts);
            var searchFolders = string.IsNullOrWhiteSpace(folder) ? new string[0] : new[] { folder };

            string[] guids;
            try { guids = AssetDatabase.FindAssets(filter, searchFolders); }
            catch (Exception ex) { return new { error = $"FindAssets failed: {ex.Message}" }; }

            System.Text.RegularExpressions.Regex regex = null;
            if (!string.IsNullOrWhiteSpace(namePattern))
            {
                try { regex = new System.Text.RegularExpressions.Regex(namePattern, caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase); }
                catch (Exception ex) { return new { error = $"Invalid namePattern regex: {ex.Message}" }; }
            }

            var assets = new List<object>();
            // Every FindAssets hit matches without a namePattern, so that loop may stop at maxResults; with one, only a full pass counts the matches.
            int totalMatched = regex == null ? guids.Length : 0;
            foreach (var guid in guids)
            {
                if (regex == null && assets.Count >= maxResults)
                    break;

                var assetPath = AssetDatabase.GUIDToAssetPath(guid);
                var fileName = System.IO.Path.GetFileNameWithoutExtension(assetPath);

                if (regex != null)
                {
                    if (!regex.IsMatch(fileName))
                        continue;
                    totalMatched++;
                }

                if (assets.Count >= maxResults)
                    continue;

                var assetType = AssetDatabase.GetMainAssetTypeAtPath(assetPath);
                assets.Add(new
                {
                    path = assetPath,
                    name = fileName,
                    type = assetType?.Name ?? "Unknown",
                    guid
                });
            }

            return new
            {
                success = true,
                count = assets.Count,
                totalMatched,
                truncated = totalMatched > assets.Count,
                summary = $"Found {assets.Count} assets" + (totalMatched > assets.Count ? $" (showing {assets.Count} of {totalMatched})" : "") + ".",
                filter,
                folder,
                assets = assets.ToArray()
            };
        }

        public static object BatchPreviewRename(
            string queryJson = null,
            string mode = "prefix",
            string prefix = null,
            string suffix = null,
            string search = null,
            string replacement = null,
            string regexPattern = null,
            string regexReplacement = null,
            int sampleLimit = DefaultSampleLimit)
        {
            if (!TryParseQuery(queryJson, out var query, out var notes, out var queryError))
                return queryError;
            if (!TryValidateRenameMode(mode, prefix, suffix, search, regexPattern, out var canonicalMode, out var modeError))
                return modeError;
            try
            {
                var preview = BuildRenamePreview(query, canonicalMode, prefix, suffix, search, replacement, regexPattern, regexReplacement);
                return SavePreview(preview, sampleLimit, notes);
            }
            catch (QueryRejectedException ex)
            {
                return ex.Payload;
            }
            catch (ArgumentException ex)
            {
                return new { error = ex.Message };
            }
        }

        public static object BatchPreviewSetProperty(
            string queryJson = null,
            string componentType = null,
            string propertyName = null,
            string value = null,
            string referencePath = null,
            string referenceName = null,
            string assetPath = null,
            int sampleLimit = DefaultSampleLimit,
            string referenceEntityId = null)
        {
            if (!TryParseQuery(queryJson, out var query, out var notes, out var queryError))
                return queryError;
            try
            {
                var preview = BuildSetPropertyPreview(query, componentType, propertyName, value, referencePath, referenceName, assetPath, referenceEntityId);
                return SavePreview(preview, sampleLimit, notes);
            }
            catch (QueryRejectedException ex)
            {
                return ex.Payload;
            }
            catch (ArgumentException ex)
            {
                return new { error = ex.Message };
            }
        }

        public static object BatchPreviewReplaceMaterial(string queryJson = null,
            string materialPath = null, int sampleLimit = DefaultSampleLimit)
        {
            if (!TryParseQuery(queryJson, out var query, out var notes, out var queryError))
                return queryError;
            try
            {
                var preview = BuildReplaceMaterialPreview(query, materialPath);
                return SavePreview(preview, sampleLimit, notes);
            }
            catch (QueryRejectedException ex)
            {
                return ex.Payload;
            }
            catch (ArgumentException ex)
            {
                return new { error = ex.Message };
            }
        }

        public static object BatchExecute(
            string confirmToken,
            bool runAsync = true,
            int chunkSize = 100,
            int progressGranularity = 10)
        {
            chunkSize = Mathf.Clamp(chunkSize, 1, 200);

            if (Validate.Required(confirmToken, "confirmToken") is object err)
                return err;

            var preview = BatchPersistence.GetPreview(confirmToken);
            if (preview == null)
                return new { success = false, error = "Invalid or expired confirmToken. Call preview again to get a new token." };

            // What we need to ask the surface profile about is the token, not this skill's own metadata:
            // what's ever revoked is never this skill — it's the preview that mints the token, which is
            // ReadOnly and available under every profile.
            // This check runs before RemovePreview, so on rejection the token stays valid — the user can
            // switch the profile back and continue executing without going through preview again.
            var withdrawn = SurfaceRejectionForKind(preview.kind, "batch_job:execute",
                "the operation this confirmToken was minted for");
            if (withdrawn != null)
                return withdrawn;

            if (preview.executableCount <= 0)
            {
                BatchPersistence.RemovePreview(confirmToken);
                return new { success = false, error = "Preview contains no executable changes." };
            }

            BatchPersistence.RemovePreview(confirmToken);
            var job = BatchJobService.Start(preview, chunkSize, progressGranularity);
            if (runAsync || preview.executableCount > chunkSize)
            {
                return new
                {
                    success = true,
                    status = "accepted",
                    jobId = job.jobId,
                    workflowId = job.relatedWorkflowId,
                    totalItems = job.totalItems,
                    message = "Batch job created. Use job:status/job:wait or batch_job:report after completion."
                };
            }

            // 50ms budget per item, floor of 5s, then clamped to the shared main-thread wait ceiling,
            // so an oversized inline preview can't let Wait freeze the editor past the allowed duration.
            var inlineTimeoutMs = Math.Min(BatchJobService.MaxWaitTimeoutMs,
                Math.Max(5000, preview.executableCount * 50));
            var completed = BatchJobService.Wait(job.jobId, inlineTimeoutMs);
            if (completed == null)
                return new { success = false, error = "Job disappeared during execution." };

            return new
            {
                success = completed.status == "completed",
                status = completed.status,
                jobId = completed.jobId,
                reportId = completed.reportId,
                workflowId = completed.relatedWorkflowId,
                resultSummary = completed.resultSummary,
                error = completed.error
            };
        }

        public static object BatchReportGet(string reportId)
        {
            if (Validate.Required(reportId, "reportId") is object err)
                return err;
            var report = BatchPersistence.GetReport(reportId);
            if (report == null)
                return new { success = false, error = $"Report not found: {reportId}" };

            return new
            {
                success = true,
                reportId = report.reportId,
                kind = report.kind,
                status = report.status,
                summary = report.summary,
                createdAt = report.createdAt,
                workflowId = report.workflowId,
                jobId = report.jobId,
                rollbackAvailable = report.rollbackAvailable,
                query = report.query,
                operation = report.operation,
                totals = report.totals,
                failureGroups = report.failureGroups,
                items = report.items
            };
        }

        public static object BatchReportList(int limit = 20)
        {
            var reports = BatchPersistence.ListReports(limit);
            return new
            {
                success = true,
                count = reports.Length,
                reports = reports.Select(report => new
                {
                    report.reportId,
                    report.kind,
                    report.status,
                    report.summary,
                    report.createdAt,
                    report.workflowId,
                    report.jobId,
                    report.totals
                }).ToArray()
            };
        }

        public static object JobStatus(string jobId, bool includeDetails = false)
        {
            if (Validate.Required(jobId, "jobId") is object err)
                return err;

            var job = AsyncJobService.Get(jobId);
            if (job == null)
                return new { success = false, error = $"Job not found: {jobId}" };

            bool resultAvailable = job.resultData != null && job.resultData.Count > 0;

            return new
            {
                success = true,
                jobId = job.jobId,
                kind = job.kind,
                status = job.status,
                progress = job.progress,
                currentStage = job.currentStage,
                progressStage = job.progressStage,
                recentProgress = job.progressEvents?.Skip(System.Math.Max(0, job.progressEvents.Count - 5)).ToArray(),
                startedAt = job.startedAt,
                updatedAt = job.updatedAt,
                warnings = job.warnings,
                resultSummary = job.resultSummary,
                workflowId = job.relatedWorkflowId,
                reportId = job.reportId,
                canCancel = job.canCancel && !IsTerminalStatus(job.status),
                error = job.error,
                resultAvailable,
                resultHint = includeDetails ? null : BuildJobResultHint(job, "job:status", resultAvailable),
                details = includeDetails ? job.resultData : null
            };
        }

        public static object JobProgress(string jobId, int offset = 0)
        {
            if (Validate.Required(jobId, "jobId") is object err)
                return err;

            var job = AsyncJobService.Get(jobId);
            if (job == null)
                return new { success = false, error = $"Job not found: {jobId}" };

            return AsyncJobService.BuildProgressSnapshot(job, offset);
        }

        public static object JobLogs(string jobId, int limit = 100)
        {
            if (Validate.Required(jobId, "jobId") is object err)
                return err;

            var job = AsyncJobService.Get(jobId);
            if (job == null)
                return new { success = false, error = $"Job not found: {jobId}" };

            return new
            {
                success = true,
                jobId = job.jobId,
                status = job.status,
                logs = job.logs.OrderBy(entry => entry.timestamp).Take(Math.Max(1, limit)).ToArray()
            };
        }

        public static object JobList(int limit = 20)
        {
            var jobs = AsyncJobService.List(limit);
            return new
            {
                success = true,
                count = jobs.Length,
                jobs = jobs.Select(job => new
                {
                    job.jobId,
                    job.kind,
                    job.status,
                    job.progress,
                    job.currentStage,
                    job.startedAt,
                    job.updatedAt,
                    job.resultSummary,
                    workflowId = job.relatedWorkflowId,
                    job.reportId,
                    canCancel = job.canCancel && !IsTerminalStatus(job.status)
                }).ToArray()
            };
        }

        // The default value must equal the clamp ceiling, never exceed it: writing 10000 would make the
        // manifest (and in turn the agent) believe omitting this parameter waits up to 10s, while
        // AsyncJobService.Wait always clamps to 2000.
        public static object JobWait(string jobId, int timeoutMs = 2000, bool includeDetails = false)
        {
            if (Validate.Required(jobId, "jobId") is object err)
                return err;

            var job = AsyncJobService.Wait(jobId, timeoutMs, out var waitNotSupported);
            if (job == null)
                return new { success = false, error = $"Job not found: {jobId}" };

            bool resultAvailable = job.resultData != null && job.resultData.Count > 0;

            return new
            {
                success = true,
                jobId = job.jobId,
                status = job.status,
                progress = job.progress,
                currentStage = job.currentStage,
                reportId = job.reportId,
                workflowId = job.relatedWorkflowId,
                resultSummary = job.resultSummary,
                error = job.error,
                resultAvailable,
                resultHint = includeDetails ? null : BuildJobResultHint(job, "job:wait", resultAvailable),
                details = includeDetails ? job.resultData : null,
                terminal = IsTerminalStatus(job.status),
                waitNotSupported,
                hint = waitNotSupported
                    ? $"Job kind '{job.kind}' advances via Unity's own engine loop (compilation/package manager/test runner/play mode/build pipeline) and cannot be progressed by blocking the main thread. Poll GET /jobs/{job.jobId} or subscribe to GET /events instead."
                    : null
            };
        }

        public static object JobCancel(string jobId)
        {
            if (Validate.Required(jobId, "jobId") is object err)
                return err;

            var job = AsyncJobService.Cancel(jobId);
            if (job == null)
                return new { success = false, error = $"Job not found: {jobId}" };

            return new
            {
                success = true,
                jobId = job.jobId,
                status = job.status,
                resultSummary = job.resultSummary,
                warnings = job.warnings
            };
        }

        public static object BatchFixMissingScripts(string queryJson = null, int sampleLimit = DefaultSampleLimit)
        {
            if (!TryParseQuery(queryJson, out var query, out var notes, out var queryError))
                return queryError;
            try
            {
                return SavePreview(BuildMissingScriptsPreview(query), sampleLimit, notes);
            }
            catch (QueryRejectedException ex)
            {
                return ex.Payload;
            }
        }

        public static object BatchStandardizeNaming(string queryJson = null,
            string separator = "_",
            int sampleLimit = DefaultSampleLimit)
        {
            if (!TryParseQuery(queryJson, out var query, out var notes, out var queryError))
                return queryError;
            try
            {
                return SavePreview(BuildStandardizeNamingPreview(query, separator), sampleLimit, notes);
            }
            catch (QueryRejectedException ex)
            {
                return ex.Payload;
            }
        }

        public static object BatchSetRenderLayer(string queryJson = null,
            string layer = null,
            bool recursive = false, int sampleLimit = DefaultSampleLimit)
        {
            if (!TryParseQuery(queryJson, out var query, out var notes, out var queryError))
                return queryError;
            try
            {
                var preview = BuildSetLayerPreview(query, layer, recursive);
                return SavePreview(preview, sampleLimit, notes);
            }
            catch (QueryRejectedException ex)
            {
                return ex.Payload;
            }
            catch (ArgumentException ex)
            {
                return new { error = ex.Message };
            }
        }

        public static object BatchReplaceMaterial(string queryJson = null,
            string materialPath = null, int sampleLimit = DefaultSampleLimit)
        {
            if (!TryParseQuery(queryJson, out var query, out var notes, out var queryError))
                return queryError;
            try
            {
                var preview = BuildReplaceMaterialPreview(query, materialPath);
                return SavePreview(preview, sampleLimit, notes);
            }
            catch (QueryRejectedException ex)
            {
                return ex.Payload;
            }
            catch (ArgumentException ex)
            {
                return new { error = ex.Message };
            }
        }

        public static object BatchValidateSceneObjects(int issueLimit = 100)
        {
            var scene = ValidationSkills.ValidateScene(checkEmptyGameObjects: true);
            var missingReferences = ValidationSkills.ValidateMissingReferences(issueLimit);
            return new
            {
                success = true,
                summary = "Combined scene validation report generated.",
                scene = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(scene)),
                missingReferences = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(missingReferences))
            };
        }

        public static object BatchCleanupTempObjects(string queryJson = null,
            string patternsCsv = null,
            int sampleLimit = DefaultSampleLimit)
        {
            if (!TryParseQuery(queryJson, out var query, out var notes, out var queryError))
                return queryError;
            try
            {
                return SavePreview(BuildCleanupTempObjectsPreview(query, patternsCsv), sampleLimit, notes);
            }
            catch (QueryRejectedException ex)
            {
                return ex.Payload;
            }
        }
    }
}

// Producer:Betsy
