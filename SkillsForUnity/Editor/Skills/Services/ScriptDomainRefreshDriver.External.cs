using UnityEditor;

namespace UnitySkills
{
    internal static partial class ScriptDomainRefreshDriver
    {
        /// <summary>
        /// Flushes one observed external script batch before a dependent skill runs. The returned true means the
        /// request must be intercepted while its new assemblies compile and reload.
        /// </summary>
        internal static bool RefreshExternalChanges() => RefreshExternalChanges(out _);

        internal static bool RefreshExternalChanges(out BatchJobRecord activeCompileJob)
        {
            activeCompileJob = null;
            var testWatcher = HooksForTests?.ExternalWatcherForTests;
            if (HooksForTests != null && testWatcher == null)
                return false;

            if (testWatcher == null)
            {
                if (BatchPersistence.HasActiveCompileJobs)
                {
                    string existingId = BatchPersistence.ActiveCompileJobId;
                    if (!string.IsNullOrEmpty(existingId))
                        activeCompileJob = BatchPersistence.GetJob(existingId);
                    return true;
                }
                ExternalScriptWatcherService.FlushSuppressedEvents();
                if (!ExternalScriptWatcherService.PendingScriptChanges)
                    return false;
            }
            else if (!testWatcher.Pending)
            {
                return false;
            }

            long sequence = testWatcher != null ? testWatcher.Sequence : ExternalScriptWatcherService.PendingSequence;
            long startedAt = UtcNowTicks;
            int startsBefore = CompilationStartCount;
            string[] paths;
            using (var capture = ScriptDomainImportCapture.Begin())
            {
                RefreshAssets();
                paths = capture.Paths;
            }

            if (testWatcher != null)
                testWatcher.ConsumeThrough(sequence);
            else
                ExternalScriptWatcherService.ConsumeThrough(sequence);

            bool hasCapturedScriptImports = paths != null && paths.Length > 0;
            bool compilationRequested = RequestCompilationIfNeeded(startsBefore, scriptChanges: hasCapturedScriptImports);
            bool compilationStarted = CompilationStartCount > startsBefore || IsCompiling || compilationRequested;
            if (!compilationStarted && !hasCapturedScriptImports)
                return false;

            if (testWatcher != null)
                return true;

            var job = AsyncJobService.StartRefreshCompileJob(paths, startedAt,
                compilationStartsBefore: startsBefore,
                operation: "external_script_watch",
                requireCompilation: true);
            job.metadata["externalScriptSequence"] = sequence;
            BatchPersistence.UpsertJob(job);
            BatchPersistence.FlushIfDirty();
            EditorBackgroundKeepAlive.PulseMainThread();
            activeCompileJob = job;
            return true;
        }

        internal static bool RequestScriptReloadOnce(int cycleId)
        {
            const string key = "UnitySkills_ScriptReloadRequestedCycle";
            if (HooksForTests != null)
            {
                if (!HooksForTests.ReloadCycles.Add(cycleId))
                    return false;
                bool requested = RequestScriptReload();
                if (!requested)
                    HooksForTests.ReloadCycles.Remove(cycleId);
                return requested;
            }

            if (SessionState.GetInt(key, int.MinValue) == cycleId)
                return false;
            SessionState.SetInt(key, cycleId);
            bool success = RequestScriptReload();
            if (!success)
                SessionState.SetInt(key, int.MinValue);
            return success;
        }
    }
}

// Producer:Betsy
