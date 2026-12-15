using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UnitySkills.Tests
{
    [TestFixture]
    public class BackgroundRuntimeIntegrationTests
    {
        private readonly List<string> _cleanupJobs = new List<string>();
        private readonly List<string> _cleanupFiles = new List<string>();

        private enum MockBackgroundBehavior
        {
            ResetAndDisableNonBackgroundDevices = 0,
            IgnoreFocus = 1
        }

        private enum MockEditorInputBehaviorInPlayMode
        {
            PointersAndKeyboardsRespectGameViewFocus = 0,
            AllDeviceInputAlwaysGoesToGameView = 1
        }

        private sealed class MockInputSettings
        {
            public MockBackgroundBehavior backgroundBehavior { get; set; }
            public MockEditorInputBehaviorInPlayMode editorInputBehaviorInPlayMode { get; set; }
        }

        private sealed class PartialMockInputSettings
        {
            public MockBackgroundBehavior backgroundBehavior { get; set; }
        }

        private sealed class ActionDisposable : IDisposable
        {
            private readonly Action _onDispose;
            private bool _disposed;

            internal ActionDisposable(Action onDispose) => _onDispose = onDispose;

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _onDispose?.Invoke();
            }
        }

        [SetUp]
        public void SetUp()
        {
            PlayCaptureService.ResetForTests();
            EditorBackgroundKeepAlive.ResetForTests();
            EditorBackgroundKeepAlive.SuppressOsCallsForTests = true;
            InputSimulationService.UnfocusedInputSettingsScope.ResetForTests();
            ClearServiceTestHooks();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var jobId in _cleanupJobs)
            {
                var job = AsyncJobService.Get(jobId);
                if (job != null && job.status != "completed" && job.status != "failed" && job.status != "cancelled")
                    AsyncJobService.Cancel(jobId);
                BatchPersistence.RemoveJob(jobId);
            }
            _cleanupJobs.Clear();

            foreach (var path in _cleanupFiles)
            {
                if (File.Exists(path))
                    File.Delete(path);
                if (File.Exists(path + ".meta"))
                    File.Delete(path + ".meta");
            }
            _cleanupFiles.Clear();

            ClearServiceTestHooks();
            PlayCaptureService.ResetForTests();
            InputSimulationService.UnfocusedInputSettingsScope.ResetForTests();
            EditorBackgroundKeepAlive.ResetForTests();
            EditorBackgroundKeepAlive.SuppressOsCallsForTests = false;
            BatchPersistence.FlushIfDirty();
        }

        private static void ClearServiceTestHooks()
        {
            RuntimeScenarioService.PlayingForTests = null;
            RuntimeScenarioService.SetPlayingForTests = null;
            RuntimeScenarioService.BackgroundForTests = null;
            RuntimeScenarioService.SetBackgroundForTests = null;
            RuntimeScenarioService.FrameForTests = null;
            RuntimeScenarioService.LogWindowForTests = null;
            RuntimeScenarioService.LogSeqForTests = null;
            RuntimeScenarioService.ExecuteForTests = null;
            RuntimeScenarioService.CompileFailedForTests = null;
            PlayCaptureService.AcquireExecutionScopeForTests = null;
            PlayCaptureService.FrameCountForTests = null;
            ServerAvailabilityHelper.CompilationInProgressOverrideForTests = null;

            FilmstripService.BackgroundForTests = null;
            FilmstripService.SetBackgroundForTests = null;
            FilmstripService.PlayingForTests = null;
            FilmstripService.PausedForTests = null;
            FilmstripService.FrameForTests = null;
            FilmstripService.TimeForTests = null;
            FilmstripService.ReadFrameForTests = null;
            FilmstripService.QueuePlayerLoopForTests = null;
        }

        [Test]
        public void PlayCaptureBackgroundScope_IsAcquiredOnceAndDisposedIdempotently()
        {
            int acquired = 0;
            int disposed = 0;
            PlayCaptureService.AcquireExecutionScopeForTests = () =>
            {
                acquired++;
                return new ActionDisposable(() => disposed++);
            };

            PlayCaptureService.EnsureBackgroundScope("capture-test");
            PlayCaptureService.EnsureBackgroundScope("capture-test");
            Assert.That(acquired, Is.EqualTo(1));
            Assert.That(disposed, Is.Zero);

            PlayCaptureService.ReleaseBackgroundScope("capture-test");
            PlayCaptureService.ReleaseBackgroundScope("capture-test");
            Assert.That(disposed, Is.EqualTo(1));
        }

        [Test]
        public void PlayCaptureObservedFrames_RejectsZeroProgressAsHealthy()
        {
            Assert.That(PlayCaptureService.CalculateObservedFrames(120, 120), Is.Zero);
            Assert.That(PlayCaptureService.CalculateObservedFrames(120, 124), Is.EqualTo(4));
            Assert.That(PlayCaptureService.CalculateObservedFrames(124, 120), Is.Zero);
            Assert.That(PlayCaptureService.IsHealthyResult(0, 0), Is.False);
            Assert.That(PlayCaptureService.IsHealthyResult(0, 4), Is.True);
            Assert.That(PlayCaptureService.IsHealthyResult(1, 4), Is.False);
        }

        [Test]
        public void UnfocusedInputSettingsScope_NestedAcquireAndDoubleDispose_RestoresOriginalValuesExactly()
        {
            var settings = new MockInputSettings
            {
                backgroundBehavior = MockBackgroundBehavior.ResetAndDisableNonBackgroundDevices,
                editorInputBehaviorInPlayMode = MockEditorInputBehaviorInPlayMode.PointersAndKeyboardsRespectGameViewFocus
            };
            InputSimulationService.UnfocusedInputSettingsScope.SettingsProviderForTests = () => settings;

            var first = InputSimulationService.UnfocusedInputSettingsScope.Acquire();
            Assert.That(InputSimulationService.UnfocusedInputSettingsScope.ActiveRefCount, Is.EqualTo(1));
            Assert.That(settings.backgroundBehavior, Is.EqualTo(MockBackgroundBehavior.IgnoreFocus));
            Assert.That(settings.editorInputBehaviorInPlayMode, Is.EqualTo(MockEditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView));

            var second = InputSimulationService.UnfocusedInputSettingsScope.Acquire();
            Assert.That(InputSimulationService.UnfocusedInputSettingsScope.ActiveRefCount, Is.EqualTo(2));
            Assert.That(settings.backgroundBehavior, Is.EqualTo(MockBackgroundBehavior.IgnoreFocus));
            Assert.That(settings.editorInputBehaviorInPlayMode, Is.EqualTo(MockEditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView));

            // Disposing the first token (even twice) must not restore settings while the second is active.
            first.Dispose();
            first.Dispose();
            Assert.That(InputSimulationService.UnfocusedInputSettingsScope.ActiveRefCount, Is.EqualTo(1));
            Assert.That(settings.backgroundBehavior, Is.EqualTo(MockBackgroundBehavior.IgnoreFocus));
            Assert.That(settings.editorInputBehaviorInPlayMode, Is.EqualTo(MockEditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView));

            second.Dispose();
            second.Dispose();
            Assert.That(InputSimulationService.UnfocusedInputSettingsScope.ActiveRefCount, Is.Zero);
            Assert.That(settings.backgroundBehavior, Is.EqualTo(MockBackgroundBehavior.ResetAndDisableNonBackgroundDevices));
            Assert.That(settings.editorInputBehaviorInPlayMode, Is.EqualTo(MockEditorInputBehaviorInPlayMode.PointersAndKeyboardsRespectGameViewFocus));
        }

        [Test]
        public void UnfocusedInputSettingsScope_PartialPropertiesAndForceRestore_RemainSafeAndIdempotent()
        {
            var partial = new PartialMockInputSettings
            {
                backgroundBehavior = MockBackgroundBehavior.ResetAndDisableNonBackgroundDevices
            };
            InputSimulationService.UnfocusedInputSettingsScope.SettingsProviderForTests = () => partial;

            var scope = InputSimulationService.UnfocusedInputSettingsScope.Acquire();
            Assert.That(InputSimulationService.UnfocusedInputSettingsScope.ActiveRefCount, Is.EqualTo(1));
            Assert.That(partial.backgroundBehavior, Is.EqualTo(MockBackgroundBehavior.IgnoreFocus));

            // Simulate domain reload / play mode exit forced restoration while a token is still held.
            InputSimulationService.UnfocusedInputSettingsScope.ForceRestore();
            Assert.That(InputSimulationService.UnfocusedInputSettingsScope.ActiveRefCount, Is.Zero);
            Assert.That(partial.backgroundBehavior, Is.EqualTo(MockBackgroundBehavior.ResetAndDisableNonBackgroundDevices));

            // Stale token disposal must be a no-op and must not corrupt subsequent acquires.
            scope.Dispose();
            Assert.That(InputSimulationService.UnfocusedInputSettingsScope.ActiveRefCount, Is.Zero);

            InputSimulationService.UnfocusedInputSettingsScope.SettingsProviderForTests = () => null;
            using (var nullScope = InputSimulationService.UnfocusedInputSettingsScope.Acquire())
            {
                Assert.That(nullScope, Is.Not.Null);
                Assert.That(InputSimulationService.UnfocusedInputSettingsScope.ActiveRefCount, Is.EqualTo(1));
            }
            Assert.That(InputSimulationService.UnfocusedInputSettingsScope.ActiveRefCount, Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ConcurrentRuntimeScenarioAndFilmstripScopes_ReleasingOneKeepsRunInBackgroundUntilLastCompletes(bool releaseFilmstripFirst)
        {
            bool runInBackground = false;
            EditorBackgroundKeepAlive.GetRunInBackgroundForTests = () => runInBackground;
            EditorBackgroundKeepAlive.SetRunInBackgroundForTests = value => runInBackground = value;

            bool playing = true;
            int frame = 1;
            double time = 0.0;
            RuntimeScenarioService.PlayingForTests = () => playing;
            RuntimeScenarioService.SetPlayingForTests = value => playing = value;
            RuntimeScenarioService.FrameForTests = () => frame;
            RuntimeScenarioService.LogWindowForTests = () => new JObject { ["complete"] = true, ["Logs"] = new JArray() };
            RuntimeScenarioService.LogSeqForTests = () => 10;
            RuntimeScenarioService.ExecuteForTests = (skill, args) => "{\"status\":\"success\",\"result\":{\"value\":12}}";
            RuntimeScenarioService.CompileFailedForTests = () => false;
            ServerAvailabilityHelper.CompilationInProgressOverrideForTests = false;

            FilmstripService.PlayingForTests = () => playing;
            FilmstripService.PausedForTests = () => false;
            FilmstripService.FrameForTests = () => frame;
            FilmstripService.TimeForTests = () => time;
            FilmstripService.QueuePlayerLoopForTests = () => { };
            FilmstripService.ReadFrameForTests = () => CreateSolidTexture(8, 8, Color.green);

            string filmstripPath = "Assets/BgRuntimeConcurrent_" + Guid.NewGuid().ToString("N") + ".png";
            _cleanupFiles.Add(filmstripPath);

            const string steps = "[{\"kind\":\"assert\",\"skill\":\"editor\",\"args\":{\"action\":\"get_state\"},\"select\":\"value\",\"expected\":12}]";
            var scenarioStart = JObject.FromObject(RuntimeScenarioService.Start(steps, "play", 30));
            Assert.That(scenarioStart["error"], Is.Null, scenarioStart.ToString());
            string scenarioJobId = scenarioStart.Value<string>("jobId");
            _cleanupJobs.Add(scenarioJobId);

            Assert.That(runInBackground, Is.True);
            Assert.That(EditorBackgroundKeepAlive.ActiveScopeCount, Is.EqualTo(1));

            var filmstripStart = JObject.FromObject(FilmstripService.Start(filmstripPath, null, 4, 1, null, 128));
            Assert.That(filmstripStart.Value<string>("status"), Is.EqualTo("accepted"), filmstripStart.ToString());
            string filmstripJobId = filmstripStart.Value<string>("jobId");
            _cleanupJobs.Add(filmstripJobId);

            Assert.That(runInBackground, Is.True);
            Assert.That(EditorBackgroundKeepAlive.ActiveScopeCount, Is.EqualTo(2));

            if (releaseFilmstripFirst)
            {
                AsyncJobService.Cancel(filmstripJobId);
                Assert.That(EditorBackgroundKeepAlive.ActiveScopeCount, Is.EqualTo(1));
                Assert.That(runInBackground, Is.True, "Releasing filmstrip must not revert runInBackground while scenario is active.");

                var scenarioJob = AsyncJobService.Get(scenarioJobId);
                RuntimeScenarioService.Process(scenarioJob);
                RuntimeScenarioService.Process(scenarioJob);
                Assert.That(scenarioJob.status, Is.EqualTo("completed"), scenarioJob.error);
            }
            else
            {
                var scenarioJob = AsyncJobService.Get(scenarioJobId);
                RuntimeScenarioService.Process(scenarioJob);
                RuntimeScenarioService.Process(scenarioJob);
                Assert.That(scenarioJob.status, Is.EqualTo("completed"), scenarioJob.error);
                Assert.That(EditorBackgroundKeepAlive.ActiveScopeCount, Is.EqualTo(1));
                Assert.That(runInBackground, Is.True, "Completing scenario must not revert runInBackground while filmstrip is active.");

                AsyncJobService.Cancel(filmstripJobId);
            }

            Assert.That(EditorBackgroundKeepAlive.ActiveScopeCount, Is.Zero);
            Assert.That(runInBackground, Is.False, "runInBackground must be restored once the final active scope is released.");
        }

        private static Texture2D CreateSolidTexture(int width, int height, Color color)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            var pixels = new Color[width * height];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = color;
            texture.SetPixels(pixels);
            texture.Apply(false);
            return texture;
        }
    }
}

// Producer:Betsy
