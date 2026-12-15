using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Compilation;

namespace UnitySkills
{
    /// <summary>
    /// Centralizes deterministic script-domain imports, incremental compile fallback, and reload diagnostics.
    /// Unity APIs in this service are called only from the Editor main thread.
    /// </summary>
    internal static partial class ScriptDomainRefreshDriver
    {
        private static readonly Func<bool> CanReloadAssembliesGetter = ResolveCanReloadAssembliesGetter();
        private static int _batchDepth;
        private static int _batchCompilationStartsBefore;
        private static bool _batchHasChanges;
        private static bool _batchHasScriptChanges;

        internal sealed class TestHooks
        {
            public Action<string, ImportAssetOptions> ImportAsset;
            public Action<ImportAssetOptions> RefreshAssets;
            public Action RequestCompilation;
            public Func<int> CompilationStartCount;
            public Func<bool> IsCompiling;
            public Func<bool> IsPlaying;
            public Func<int> PlayCompilationPolicy;
            public Func<int> AutoRefreshMode;
            public Func<bool> CanReloadAssemblies;
            public Action RequestReload;
            public readonly HashSet<int> ReloadCycles = new HashSet<int>();
            public Func<long> UtcNowTicks;
            public ExternalScriptWatcherState ExternalWatcherForTests;
        }

        internal static TestHooks HooksForTests;

        internal static bool AssemblyReloadLocked
        {
            get
            {
                var hook = HooksForTests?.CanReloadAssemblies;
                if (HooksForTests != null && hook == null)
                    return false;
                if (hook != null)
                {
                    try { return !hook(); }
                    catch { return false; }
                }

                if (CanReloadAssembliesGetter == null)
                    return false;
                try
                {
                    return !CanReloadAssembliesGetter();
                }
                catch
                {
                    return false;
                }
            }
        }

        internal static bool CompileDeferredByPlayMode
        {
            get
            {
                bool playing = HooksForTests != null
                    ? HooksForTests.IsPlaying?.Invoke() == true
                    : EditorApplication.isPlaying;
                int policy = HooksForTests != null
                    ? HooksForTests.PlayCompilationPolicy?.Invoke() ?? 0
                    : EditorPrefs.GetInt("ScriptCompilationDuringPlay", 0);
                return playing && (policy == 1 || policy == 2);
            }
        }

        internal static int AutoRefreshMode => HooksForTests != null
            ? HooksForTests.AutoRefreshMode?.Invoke() ?? 1
            : EditorPrefs.GetInt("kAutoRefreshMode", 1);

        internal static bool TryGetCompileDeferralNotice(out string nextAction, string scriptPath = null)
        {
            if ((scriptPath != null && !ServerAvailabilityHelper.AffectsScriptDomain(scriptPath)) || !CompileDeferredByPlayMode)
            {
                nextAction = null;
                return false;
            }

            nextAction = "Script compilation is deferred by the current Script Changes While Playing setting. Call editor with action=stop, then wait for this job to finish.";
            return true;
        }

        internal static bool AddCompileDeferralNotice(IDictionary<string, object> result, string scriptPath = null)
        {
            if (result == null || !TryGetCompileDeferralNotice(out string nextAction, scriptPath))
                return false;

            result["compileDeferredByPlayMode"] = true;
            result["nextAction"] = nextAction;
            return true;
        }

        internal static long UtcNowTicks => HooksForTests?.UtcNowTicks?.Invoke() ?? DateTime.UtcNow.Ticks;

        /// <summary>Suppresses only watcher events matching the final file stamp after an explicit write/import.</summary>
        internal static IDisposable BeginExplicitImport(params string[] paths) => new ExplicitImportScope(paths);

        /// <summary>Coalesces a batch of script mutations into one final force refresh and compile fallback.</summary>
        internal static IDisposable BeginBatchMutation()
        {
            if (_batchDepth++ == 0)
            {
                _batchCompilationStartsBefore = CompilationStartCount;
                _batchHasChanges = false;
                _batchHasScriptChanges = false;
            }
            return new BatchMutationScope();
        }

        /// <summary>Imports a single changed script synchronously and requests an incremental compile if needed.</summary>
        internal static bool ImportScript(string path)
        {
            int startsBefore = CompilationStartCount;
            var options = ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport;
            if (HooksForTests?.ImportAsset != null)
                HooksForTests.ImportAsset(path, options);
            else if (HooksForTests != null)
                return false;
            else
                AssetDatabase.ImportAsset(path, options);
            if (_batchDepth > 0)
            {
                if (ServerAvailabilityHelper.AffectsScriptDomain(path))
                {
                    _batchHasChanges = true;
                    _batchHasScriptChanges = true;
                }
                return false;
            }
            return RequestCompilationIfNeeded(startsBefore, scriptChanges: ServerAvailabilityHelper.AffectsScriptDomain(path));
        }

        /// <summary>Refreshes the asset database using the same force-update path as a user initiated refresh.</summary>
        internal static void RefreshAssets()
        {
            if (_batchDepth > 0)
            {
                _batchHasChanges = true;
                return;
            }
            if (HooksForTests?.RefreshAssets != null)
                HooksForTests.RefreshAssets(ImportAssetOptions.ForceUpdate);
            else if (HooksForTests != null)
                return;
            else
                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
        }

        /// <summary>
        /// Requests a compile only when a script-domain change (or explicit force request) exists and Unity did not
        /// already start one. The normal incremental compiler is retained; play-mode policies remain authoritative.
        /// </summary>
        internal static bool RequestCompilationIfNeeded(int startsBefore, bool scriptChanges, bool forceRecompile = false)
        {
            if (!scriptChanges && !forceRecompile)
                return false;

            if (_batchDepth > 0)
            {
                _batchHasChanges = true;
                _batchHasScriptChanges |= scriptChanges || forceRecompile;
                return false;
            }

            if (CompilationStartCount > startsBefore || IsCompiling)
                return false;
            if (CompileDeferredByPlayMode)
                return false;

            try
            {
                var request = HooksForTests?.RequestCompilation;
                if (request != null)
                    request();
                else if (HooksForTests != null)
                    return false;
                else
                    CompilationPipeline.RequestScriptCompilation();
                return true;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning("Incremental script compilation request failed: " + ex.GetBaseException().Message);
                return false;
            }
        }

        internal static bool RequestScriptReload()
        {
            try
            {
                var request = HooksForTests?.RequestReload;
                if (request != null)
                    request();
                else if (HooksForTests != null)
                    return true;
                else
                    EditorUtility.RequestScriptReload();
                return true;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning("Script domain reload request failed: " + ex.GetBaseException().Message);
                return false;
            }
        }

        internal static bool IsCompiling => HooksForTests != null
            ? HooksForTests.IsCompiling?.Invoke() == true
            : EditorApplication.isCompiling;

        internal static int CompilationStartCount =>
            HooksForTests != null
                ? HooksForTests.CompilationStartCount?.Invoke() ?? 0
                : CompilationResultService.CompilationStartCount;

        private static Func<bool> ResolveCanReloadAssembliesGetter()
        {
            try
            {
                var method = typeof(EditorApplication).GetMethod("CanReloadAssemblies",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                return method?.CreateDelegate(typeof(Func<bool>)) as Func<bool>;
            }
            catch
            {
                return null;
            }
        }

        private sealed class ExplicitImportScope : IDisposable
        {
            private readonly string[] _paths;
            private bool _disposed;

            public ExplicitImportScope(IEnumerable<string> paths) =>
                _paths = (paths ?? Enumerable.Empty<string>()).Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;
                if (_paths.Length > 0 && HooksForTests == null)
                    ExternalScriptWatcherService.ConsumeExplicitChanges(_paths);
            }
        }

        private sealed class BatchMutationScope : IDisposable
        {
            private bool _disposed;

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;
                if (--_batchDepth != 0 || !_batchHasChanges)
                    return;

                int startsBefore = _batchCompilationStartsBefore;
                bool shouldCompile = _batchHasScriptChanges;
                _batchHasChanges = false;
                _batchHasScriptChanges = false;
                try
                {
                    RefreshAssets();
                }
                finally
                {
                    if (shouldCompile)
                        RequestCompilationIfNeeded(startsBefore, scriptChanges: true);
                }
            }
        }
    }
}

// Producer:Betsy
