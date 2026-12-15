using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class ScriptDomainRefreshDriverTests
    {
        private int _compilationStarts;
        private int _compileRequests;
        private ImportAssetOptions _importOptions;
        private ImportAssetOptions _refreshOptions;

        [SetUp]
        public void SetUp()
        {
            _compilationStarts = 4;
            _compileRequests = 0;
            ScriptDomainRefreshDriver.HooksForTests = new ScriptDomainRefreshDriver.TestHooks
            {
                ImportAsset = (_, options) => _importOptions = options,
                RefreshAssets = options => _refreshOptions = options,
                RequestCompilation = () => _compileRequests++,
                CompilationStartCount = () => _compilationStarts,
                IsCompiling = () => false,
                IsPlaying = () => false,
                PlayCompilationPolicy = () => 0,
                AutoRefreshMode = () => 1,
                CanReloadAssemblies = () => true,
                UtcNowTicks = () => DateTime.UtcNow.Ticks
            };
        }

        [TearDown]
        public void TearDown() => ScriptDomainRefreshDriver.HooksForTests = null;

        [Test]
        public void ImportScript_UsesSynchronousForceUpdateAndRequestsIncrementalCompileWhenNoCycleStarted()
        {
            bool requested = ScriptDomainRefreshDriver.ImportScript("Assets/Scripts/Widget.cs");

            Assert.That(_importOptions, Is.EqualTo(ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport));
            Assert.That(requested, Is.True);
            Assert.That(_compileRequests, Is.EqualTo(1));
        }

        [Test]
        public void ImportScript_DoesNotRequestAgainWhenImportStartedCompilation()
        {
            ScriptDomainRefreshDriver.HooksForTests.ImportAsset = (_, options) =>
            {
                _importOptions = options;
                _compilationStarts++;
            };

            bool requested = ScriptDomainRefreshDriver.ImportScript("Assets/Scripts/Widget.cs");

            Assert.That(requested, Is.False);
            Assert.That(_compileRequests, Is.Zero);
        }

        [TestCase(1)]
        [TestCase(2)]
        public void ImportScript_LeavesPlayModeCompilationPolicyInControl(int policy)
        {
            ScriptDomainRefreshDriver.HooksForTests.IsPlaying = () => true;
            ScriptDomainRefreshDriver.HooksForTests.PlayCompilationPolicy = () => policy;

            bool requested = ScriptDomainRefreshDriver.ImportScript("Assets/Scripts/Widget.cs");

            Assert.That(requested, Is.False);
            Assert.That(_compileRequests, Is.Zero);
            var result = new Dictionary<string, object>();
            Assert.That(ScriptDomainRefreshDriver.TryGetCompileDeferralNotice(out string nextAction), Is.True);
            Assert.That(nextAction, Does.Contain("editor with action=stop"));
            Assert.That(ScriptDomainRefreshDriver.AddCompileDeferralNotice(result), Is.True);
            Assert.That(result["compileDeferredByPlayMode"], Is.EqualTo(true));
            Assert.That(result["nextAction"], Is.EqualTo(nextAction));
        }

        [Test]
        public void ImportScript_TextFileDoesNotRequestScriptCompilation()
        {
            bool requested = ScriptDomainRefreshDriver.ImportScript("Assets/UnitySkillsTests/Probe.txt");

            Assert.That(_importOptions, Is.EqualTo(ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport));
            Assert.That(requested, Is.False);
            Assert.That(_compileRequests, Is.Zero);
        }

        [Test]
        public void CompileDeferralNotice_IsOmittedForNonScriptAssets()
        {
            ScriptDomainRefreshDriver.HooksForTests.IsPlaying = () => true;
            ScriptDomainRefreshDriver.HooksForTests.PlayCompilationPolicy = () => 2;
            var result = new Dictionary<string, object>();

            bool added = ScriptDomainRefreshDriver.AddCompileDeferralNotice(result, "Assets/UnitySkillsTests/Probe.txt");

            Assert.That(ScriptDomainRefreshDriver.TryGetCompileDeferralNotice(out string nextAction, "Assets/UnitySkillsTests/Probe.txt"), Is.False);
            Assert.That(nextAction, Is.Null);
            Assert.That(added, Is.False);
            Assert.That(result, Is.Empty);
        }

        [Test]
        public void BatchMutation_RefreshesAndRequestsOnceAfterAllImports()
        {
            int refreshes = 0;
            ScriptDomainRefreshDriver.HooksForTests.RefreshAssets = _ => refreshes++;
            using (ScriptDomainRefreshDriver.BeginBatchMutation())
            {
                ScriptDomainRefreshDriver.ImportScript("Assets/A.cs");
                ScriptDomainRefreshDriver.ImportScript("Assets/B.cs");
                Assert.That(_compileRequests, Is.Zero);
                Assert.That(refreshes, Is.Zero);
            }
            Assert.That(refreshes, Is.EqualTo(1));
            Assert.That(_compileRequests, Is.EqualTo(1));
        }

        [Test]
        public void ReloadRequest_DeduplicatesJobsInTheSameCycle()
        {
            int requests = 0;
            ScriptDomainRefreshDriver.HooksForTests.RequestReload = () => requests++;
            ScriptDomainRefreshDriver.RequestScriptReloadOnce(7);
            ScriptDomainRefreshDriver.RequestScriptReloadOnce(7);
            ScriptDomainRefreshDriver.RequestScriptReloadOnce(8);
            Assert.That(requests, Is.EqualTo(2));
        }

        [Test]
        public void RefreshAssets_UsesForceUpdate()
        {
            ScriptDomainRefreshDriver.RefreshAssets();

            Assert.That(_refreshOptions, Is.EqualTo(ImportAssetOptions.ForceUpdate));
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public void AssemblyReloadLocked_UsesCanReloadResultWithoutReflectionInvocation(bool canReload, bool locked)
        {
            ScriptDomainRefreshDriver.HooksForTests.CanReloadAssemblies = () => canReload;

            Assert.That(ScriptDomainRefreshDriver.AssemblyReloadLocked, Is.EqualTo(locked));
        }

        [Test]
        public void RefreshExternalChanges_IgnoresStaleOrEchoEventsWhenRefreshImportsNoScripts()
        {
            int refreshes = 0;
            var watcher = new ExternalScriptWatcherState(8);
            watcher.Record("Assets/DeletedBeforeRefresh.cs", DateTime.UtcNow.Ticks);
            ScriptDomainRefreshDriver.HooksForTests.ExternalWatcherForTests = watcher;
            ScriptDomainRefreshDriver.HooksForTests.RefreshAssets = options =>
            {
                refreshes++;
                _refreshOptions = options;
            };

            bool intercepted = ScriptDomainRefreshDriver.RefreshExternalChanges();

            Assert.That(intercepted, Is.False);
            Assert.That(refreshes, Is.EqualTo(1));
            Assert.That(_refreshOptions, Is.EqualTo(ImportAssetOptions.ForceUpdate));
            Assert.That(_compileRequests, Is.Zero, "A no-op refresh must not force an unconditional script compilation.");
            Assert.That(watcher.Pending, Is.False, "The stale watcher sequence must still be consumed.");
        }

        [Test]
        public void RefreshExternalChanges_RequestsIncrementalCompileOnlyWhenRefreshCapturesScriptImports()
        {
            var watcher = new ExternalScriptWatcherState(8);
            watcher.Record("Assets/ExternalWidget.cs", DateTime.UtcNow.Ticks);
            ScriptDomainRefreshDriver.HooksForTests.ExternalWatcherForTests = watcher;
            ScriptDomainRefreshDriver.HooksForTests.RefreshAssets = _ =>
                ScriptDomainImportCapture.Record(new[] { "Assets/ExternalWidget.cs" });

            bool intercepted = ScriptDomainRefreshDriver.RefreshExternalChanges();

            Assert.That(intercepted, Is.True);
            Assert.That(_compileRequests, Is.EqualTo(1));
            Assert.That(watcher.Pending, Is.False);
        }

        [Test]
        public void RefreshExternalChanges_DoesNotDuplicateCompileRequestWhenRefreshAlreadyStartedCompilation()
        {
            var watcher = new ExternalScriptWatcherState(8);
            watcher.Record("Packages/com.example.local/Runtime/Marker.cs", DateTime.UtcNow.Ticks);
            ScriptDomainRefreshDriver.HooksForTests.ExternalWatcherForTests = watcher;
            ScriptDomainRefreshDriver.HooksForTests.RefreshAssets = _ => _compilationStarts++;

            bool intercepted = ScriptDomainRefreshDriver.RefreshExternalChanges();

            Assert.That(intercepted, Is.True);
            Assert.That(_compileRequests, Is.Zero);
            Assert.That(watcher.Pending, Is.False);
        }
    }
}

// Producer:Betsy
