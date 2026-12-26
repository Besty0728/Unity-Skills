using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class VisualEvidenceAuditTests
    {
        private readonly List<string> _jobs = new List<string>();
        private bool _playing;
        private bool _background;
        private int _frame;
        private JObject _logs;

        [SetUp]
        public void SetUp()
        {
            _playing = false;
            _background = false;
            _frame = 0;
            _logs = new JObject { ["complete"] = true, ["Logs"] = new JArray() };
            RuntimeScenarioService.PlayingForTests = () => _playing;
            RuntimeScenarioService.SetPlayingForTests = value => _playing = value;
            RuntimeScenarioService.BackgroundForTests = () => _background;
            RuntimeScenarioService.SetBackgroundForTests = value => _background = value;
            RuntimeScenarioService.FrameForTests = () => _frame;
            RuntimeScenarioService.LogWindowForTests = () => _logs;
            RuntimeScenarioService.LogSeqForTests = () => 1;
            RuntimeScenarioService.ExecuteForTests = (skill, args) => "{\"status\":\"success\",\"result\":{\"value\":12}}";
            RuntimeScenarioService.CompileFailedForTests = () => false;
            RuntimeScenarioService.FailureCaptureForTests = null;
            ServerAvailabilityHelper.CompilationInProgressOverrideForTests = false;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var id in _jobs) BatchPersistence.RemoveJob(id);
            _jobs.Clear();
            RuntimeScenarioService.PlayingForTests = null;
            RuntimeScenarioService.SetPlayingForTests = null;
            RuntimeScenarioService.BackgroundForTests = null;
            RuntimeScenarioService.SetBackgroundForTests = null;
            RuntimeScenarioService.FrameForTests = null;
            RuntimeScenarioService.LogWindowForTests = null;
            RuntimeScenarioService.LogSeqForTests = null;
            RuntimeScenarioService.ExecuteForTests = null;
            RuntimeScenarioService.CompileFailedForTests = null;
            RuntimeScenarioService.FailureCaptureForTests = null;
            ServerAvailabilityHelper.CompilationInProgressOverrideForTests = null;
            BatchPersistence.FlushIfDirty();
        }

        private BatchJobRecord StartScenario(string steps, bool captureOnFailure = true)
        {
            var response = JObject.FromObject(RuntimeScenarioService.Start(steps, "edit", 30, null, captureOnFailure));
            Assert.That(response["error"], Is.Null, response.ToString());
            string id = response.Value<string>("jobId");
            _jobs.Add(id);
            return AsyncJobService.Get(id);
        }

        [Test]
        public void RuntimeScenario_FailureCapturesEvidenceAndWritesAuditLog()
        {
            string capturedPath = null;
            RuntimeScenarioService.FailureCaptureForTests = fullPath =>
            {
                capturedPath = fullPath;
                return new Dictionary<string, object>
                {
                    ["path"] = "Library/UnitySkills/visual-evidence/test_failure.png",
                    ["absolutePath"] = fullPath,
                    ["width"] = 320,
                    ["height"] = 180
                };
            };

            const string failingSteps = "[{\"kind\":\"assert\",\"skill\":\"editor\",\"args\":{\"action\":\"get_state\"},\"select\":\"value\",\"expected\":99}]";
            var job = StartScenario(failingSteps, captureOnFailure: true);
            RuntimeScenarioService.Process(job);

            Assert.That(job.status, Is.EqualTo("failed"));
            Assert.That(capturedPath, Is.Not.Null);
            Assert.That(capturedPath.Replace('\\', '/'), Does.EndWith($"Library/UnitySkills/visual-evidence/{job.jobId}_failure.png"));
            Assert.That(job.resultData.ContainsKey("failureEvidence"), Is.True);

            SkillsAuditLog.FlushSync();
            var recent = SkillsAuditLog.ReadRecent(30).OfType<JObject>().ToList();
            Assert.That(recent.Any(e =>
                e.Value<string>("type") == "visual_evidence" &&
                e.Value<string>("jobId") == job.jobId), Is.True);
        }

        [Test]
        public void RuntimeScenario_CaptureOnFailureFalseSkipsCapture()
        {
            int calls = 0;
            RuntimeScenarioService.FailureCaptureForTests = _ => { calls++; return new { path = "Library/UnitySkills/visual-evidence/unused.png" }; };

            const string failingSteps = "[{\"kind\":\"assert\",\"skill\":\"editor\",\"args\":{\"action\":\"get_state\"},\"select\":\"value\",\"expected\":99}]";
            var job = StartScenario(failingSteps, captureOnFailure: false);
            RuntimeScenarioService.Process(job);

            Assert.That(job.status, Is.EqualTo("failed"));
            Assert.That(calls, Is.Zero);
            Assert.That(job.resultData.ContainsKey("failureEvidence"), Is.False);
        }

        [Test]
        public void RuntimeScenario_PassDoesNotTriggerFailureCapture()
        {
            int calls = 0;
            RuntimeScenarioService.FailureCaptureForTests = _ => { calls++; return new { path = "Library/UnitySkills/visual-evidence/unused.png" }; };

            const string passingSteps = "[{\"kind\":\"assert\",\"skill\":\"editor\",\"args\":{\"action\":\"get_state\"},\"select\":\"value\",\"expected\":12}]";
            var job = StartScenario(passingSteps, captureOnFailure: true);
            RuntimeScenarioService.Process(job);
            RuntimeScenarioService.Process(job);

            Assert.That(job.status, Is.EqualTo("completed"));
            Assert.That(calls, Is.Zero);
            Assert.That(job.resultData.ContainsKey("failureEvidence"), Is.False);
        }

        [Test]
        public void SkillRouter_ExtractsUniqueVisualEvidencePathsAndIgnoresNonImages()
        {
            var payload = new
            {
                path = "Assets/Screenshots/after.png",
                beforePath = "Assets/Screenshots/before.png",
                afterPath = "Assets/Screenshots/after.png",
                diffPath = "Assets/Screenshots/diff.png",
                note = "not an image",
                image = "iVBORw0KGgoAAAANSUhEUg=="
            };

            var extracted = SkillRouter.TryExtractVisualEvidencePaths(payload);
            Assert.That(extracted, Is.EqualTo(new[]
            {
                "Assets/Screenshots/after.png",
                "Assets/Screenshots/before.png",
                "Assets/Screenshots/diff.png"
            }));
        }

        [Test]
        public void AuditWindow_ExtractImagePathsDeduplicatesEquivalentRelativeAndAbsolutePaths()
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? Directory.GetCurrentDirectory();
            string relPath = "Library/UnitySkills/visual-evidence/sample_failure.png";
            string absPath = Path.GetFullPath(Path.Combine(projectRoot, relPath));

            var raw = new JObject
            {
                ["type"] = "visual_evidence",
                ["path"] = relPath,
                ["absolutePath"] = absPath,
                ["image"] = "ignored_base64.png",
                ["nested"] = new JObject
                {
                    ["beforePath"] = "Assets/Screenshots/a.png",
                    ["afterPath"] = "Assets/Screenshots/b.jpg",
                    ["extra1"] = "Assets/Screenshots/c.jpeg",
                    ["extra2"] = "Assets/Screenshots/d.png",
                    ["text"] = "Assets/Scripts/Foo.cs"
                }
            }.ToString();

            var paths = UnitySkillsAuditWindow.ExtractImagePaths(raw);
            Assert.That(paths.Count, Is.EqualTo(4));
            Assert.That(paths[0], Is.EqualTo(relPath));
            Assert.That(paths, Does.Contain("Assets/Screenshots/a.png"));
            Assert.That(paths, Does.Contain("Assets/Screenshots/b.jpg"));
            Assert.That(paths, Does.Contain("Assets/Screenshots/c.jpeg"));
            Assert.That(paths, Does.Not.Contain("Assets/Scripts/Foo.cs"));
        }
    }
}

// Producer:Betsy
