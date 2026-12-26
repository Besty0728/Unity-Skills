using System;
using System.IO;
using NUnit.Framework;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class BootstrapAutoStartServiceTests
    {
        private string _tempRoot;
        private string _savedOverride;

        [SetUp]
        public void SetUp()
        {
            _savedOverride = BootstrapAutoStartService.SignalFilePathOverride;
            _tempRoot = Path.Combine(Path.GetTempPath(), "UnitySkillsBootstrap_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempRoot);
            BootstrapAutoStartService.SignalFilePathOverride = Path.Combine(_tempRoot, BootstrapAutoStartService.SignalFileName);
        }

        [TearDown]
        public void TearDown()
        {
            BootstrapAutoStartService.SignalFilePathOverride = _savedOverride;
            try
            {
                if (Directory.Exists(_tempRoot))
                    Directory.Delete(_tempRoot, true);
            }
            catch (IOException)
            {
                // Ignore temp cleanup races.
            }
        }

        [Test]
        public void TryConsumeSignalFile_MissingFile_ReturnsFalse()
        {
            Assert.That(
                BootstrapAutoStartService.TryConsumeSignalFile(BootstrapAutoStartService.SignalFilePath, DateTime.UtcNow),
                Is.False);
        }

        [Test]
        public void TryConsumeSignalFile_ValidSignal_ReturnsTrueOnceAndDeletesFile()
        {
            var now = new DateTime(2026, 12, 26, 8, 10, 0, DateTimeKind.Utc);
            string path = BootstrapAutoStartService.SignalFilePath;
            File.WriteAllText(path,
                "{\"schemaVersion\":1,\"createdAtUtc\":\"2026-12-26T08:05:00Z\",\"ttlSeconds\":900,\"source\":\"skill-bootstrap\"}");

            Assert.That(BootstrapAutoStartService.TryConsumeSignalFile(path, now), Is.True);
            Assert.That(File.Exists(path), Is.False, "Bootstrap signal must be deleted on consumption.");
            Assert.That(BootstrapAutoStartService.TryConsumeSignalFile(path, now), Is.False);
        }

        [Test]
        public void TryConsumeSignalFile_ExpiredSignal_ReturnsFalseAndDeletesFile()
        {
            var now = new DateTime(2026, 12, 26, 9, 0, 0, DateTimeKind.Utc);
            string path = BootstrapAutoStartService.SignalFilePath;
            File.WriteAllText(path,
                "{\"schemaVersion\":1,\"createdAtUtc\":\"2026-12-26T08:00:00Z\",\"ttlSeconds\":900,\"source\":\"skill-bootstrap\"}");

            Assert.That(BootstrapAutoStartService.TryConsumeSignalFile(path, now), Is.False);
            Assert.That(File.Exists(path), Is.False, "Expired signal files must still be cleaned up.");
        }

        [Test]
        public void TryConsumeSignalFile_TtlExceedingCap_IsClampedToMaxTtl()
        {
            var now = new DateTime(2026, 12, 26, 8, 40, 0, DateTimeKind.Utc);
            string path = BootstrapAutoStartService.SignalFilePath;
            File.WriteAllText(path,
                "{\"schemaVersion\":1,\"createdAtUtc\":\"2026-12-26T08:00:00Z\",\"ttlSeconds\":99999,\"source\":\"skill-bootstrap\"}");

            Assert.That(BootstrapAutoStartService.TryConsumeSignalFile(path, now), Is.False,
                "Signals older than MaxTtlSeconds must be rejected even if the payload asks for a longer TTL.");
            Assert.That(File.Exists(path), Is.False);
        }

        [Test]
        public void TryConsumeSignalFile_CorruptOrWrongSchema_ReturnsFalseAndDeletesFile()
        {
            var now = new DateTime(2026, 12, 26, 8, 10, 0, DateTimeKind.Utc);
            string path = BootstrapAutoStartService.SignalFilePath;

            File.WriteAllText(path, "{bad json");
            Assert.That(BootstrapAutoStartService.TryConsumeSignalFile(path, now), Is.False);
            Assert.That(File.Exists(path), Is.False);

            File.WriteAllText(path, "{\"schemaVersion\":2,\"createdAtUtc\":\"2026-12-26T08:09:00Z\",\"ttlSeconds\":900}");
            Assert.That(BootstrapAutoStartService.TryConsumeSignalFile(path, now), Is.False);
            Assert.That(File.Exists(path), Is.False);
        }
    }
}

// Producer:Betsy
