using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// Tests for UnityCliService's configuration and CLI detection behavior.
    /// Doesn't depend on whether Unity CLI is actually installed locally; failure paths are covered via temporary scripts.
    /// </summary>
    [TestFixture]
    public class UnityCliServiceTests
    {
        private string _configDir;
        private string _configFile;
        private bool _configExisted;
        private byte[] _originalConfigBytes;

        [SetUp]
        public void SetUp()
        {
            _configDir = Path.Combine(Application.dataPath, "../Library/UnitySkills");
            _configFile = Path.Combine(_configDir, "cli_config.json");

            // Back up the real binding config, to avoid the test corrupting user data.
            _configExisted = File.Exists(_configFile);
            _originalConfigBytes = _configExisted ? File.ReadAllBytes(_configFile) : null;

            ClearConfigCache();
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                if (_configExisted)
                {
                    // Restore the original config.
                    Directory.CreateDirectory(_configDir);
                    File.WriteAllBytes(_configFile, _originalConfigBytes);
                }
                else if (File.Exists(_configFile))
                {
                    File.Delete(_configFile);
                }
            }
            catch { /* best effort */ }
            ClearConfigCache();
        }

        private static void ClearConfigCache()
        {
            typeof(UnityCliService)
                .GetField("_cached", BindingFlags.NonPublic | BindingFlags.Static)
                ?.SetValue(null, null);
            typeof(UnityCliService)
                .GetField("_cachedPipeline", BindingFlags.NonPublic | BindingFlags.Static)
                ?.SetValue(null, null);
        }

        private void WriteConfig(string json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_configFile));
            File.WriteAllText(_configFile, json);
            ClearConfigCache();
        }

        private static (bool success, string version, string error) TryGetVersion(string path)
        {
            var method = typeof(UnityCliService).GetMethod(
                "TryGetVersion", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(method, Is.Not.Null, "TryGetVersion method not found");
            object boxed = method.Invoke(null, new object[] { path });
            var type = boxed.GetType();
            bool success = (bool)type.GetField("success").GetValue(boxed);
            string version = (string)type.GetField("version").GetValue(boxed);
            string error = (string)type.GetField("error").GetValue(boxed);
            return (success, version, error);
        }

        [Test]
        public void LoadConfig_WhenFileMissing_ReturnsNullAndIsBoundFalse()
        {
            if (File.Exists(_configFile))
                File.Delete(_configFile);
            ClearConfigCache();

            Assert.That(UnityCliService.LoadConfig(), Is.Null);
            Assert.That(UnityCliService.IsBound, Is.False);
        }

        [Test]
        public void LoadConfig_WhenEnabledFalse_ReturnsConfigButIsBoundFalse()
        {
            WriteConfig(@"{ ""schemaVersion"": 1, ""enabled"": false, ""cliPath"": ""/x/unity"" }");

            var cfg = UnityCliService.LoadConfig();
            Assert.That(cfg, Is.Not.Null);
            Assert.That(cfg.enabled, Is.False);
            Assert.That(UnityCliService.IsBound, Is.False);
        }

        [Test]
        public void LoadConfig_MissingCliRunAndCliBuildKeys_DefaultToFalse()
        {
            WriteConfig(@"{ ""schemaVersion"": 1, ""enabled"": true, ""cliPath"": ""/x/unity"", ""features"": { ""coldStart"": true, ""openArgs"": true, ""cliTest"": true } }");

            var cfg = UnityCliService.LoadConfig();
            Assert.That(cfg, Is.Not.Null);
            Assert.That(cfg.features.cliRun, Is.False, "cliRun missing key must default to false");
            Assert.That(cfg.features.cliBuild, Is.False, "cliBuild missing key must default to false");
            Assert.That(cfg.features.assetsInspect, Is.False, "assetsInspect missing key must default to false");
            Assert.That(cfg.features.pipelineReadEval, Is.False, "pipelineReadEval missing key must default to false");
            Assert.That(cfg.features.playerDebug, Is.False, "playerDebug missing key must default to false");
            Assert.That(cfg.pipelineInstalled, Is.False, "pipelineInstalled missing key must default to false");
            Assert.That(cfg.pipelineVersion, Is.EqualTo(string.Empty), "pipelineVersion missing key must default to empty string");
        }

        [Test]
        public void SetFeature_PersistsNewOptInTogglesAcrossCacheClear()
        {
            WriteConfig(@"{ ""schemaVersion"": 1, ""enabled"": true, ""cliPath"": ""/x/unity"", ""cliVersion"": ""1.0.0"" }");

            UnityCliService.SetFeature(f =>
            {
                f.assetsInspect = true;
                f.pipelineReadEval = true;
                f.playerDebug = true;
            });

            ClearConfigCache();
            var reloaded = UnityCliService.LoadConfig();
            Assert.That(reloaded, Is.Not.Null);
            Assert.That(reloaded.features.assetsInspect, Is.True);
            Assert.That(reloaded.features.pipelineReadEval, Is.True);
            Assert.That(reloaded.features.playerDebug, Is.True);
            Assert.That(reloaded.features.coldStart, Is.True);
            Assert.That(reloaded.features.cliRun, Is.False);
        }

        [Test]
        public void DetectPipelineFromJson_ExtractsVersionAndInstalledState()
        {
            var missing = UnityCliService.DetectPipelineFromJson(
                @"{ ""dependencies"": { ""com.unity.textmeshpro"": ""3.0.6"" } }",
                @"{ ""dependencies"": { ""com.unity.textmeshpro"": { ""version"": ""3.0.6"" } } }");
            Assert.That(missing.installed, Is.False);
            Assert.That(missing.version, Is.EqualTo(string.Empty));
#if UNITY_6000_0_OR_NEWER
            Assert.That(missing.supportedByEditor, Is.True);
#else
            Assert.That(missing.supportedByEditor, Is.False);
#endif

            var fromManifest = UnityCliService.DetectPipelineFromJson(
                @"{ ""dependencies"": { ""com.unity.pipeline"": ""1.0.1"" } }",
                null);
            Assert.That(fromManifest.installed, Is.True);
            Assert.That(fromManifest.version, Is.EqualTo("1.0.1"));

            var fromLockOverFileManifest = UnityCliService.DetectPipelineFromJson(
                @"{ ""dependencies"": { ""com.unity.pipeline"": ""file:../pipeline"" } }",
                @"{ ""dependencies"": { ""com.unity.pipeline"": { ""version"": ""1.0.2"" } } }");
            Assert.That(fromLockOverFileManifest.installed, Is.True);
            Assert.That(fromLockOverFileManifest.version, Is.EqualTo("1.0.2"));

            var malformed = UnityCliService.DetectPipelineFromJson("{not-json", "{also-bad");
            Assert.That(malformed.installed, Is.False);
            Assert.That(malformed.version, Is.EqualTo(string.Empty));
        }

        [Test]
        public void GetHealthSummary_EmitsExactCamelCaseContract()
        {
            WriteConfig(@"{
                ""schemaVersion"": 1,
                ""enabled"": true,
                ""cliPath"": ""/usr/local/bin/unity"",
                ""cliVersion"": ""1.0.0"",
                ""features"": {
                    ""coldStart"": true,
                    ""openArgs"": false,
                    ""cliTest"": true,
                    ""cliRun"": false,
                    ""cliBuild"": true,
                    ""assetsInspect"": true,
                    ""pipelineReadEval"": false,
                    ""playerDebug"": true
                }
            }");
            typeof(UnityCliService)
                .GetField("_cachedPipeline", BindingFlags.NonPublic | BindingFlags.Static)
                ?.SetValue(null, new UnityCliService.PipelineStatus
                {
                    installed = true,
                    version = "1.0.1",
                    supportedByEditor = true
                });

            var summary = UnityCliService.GetHealthSummary();
            var json = JObject.FromObject(summary);

            Assert.That(json.Properties().Select(p => p.Name).ToArray(), Is.EqualTo(new[]
            {
                "bound", "cliVersion", "pipelineInstalled", "pipelineVersion", "features"
            }));
            Assert.That((bool)json["bound"], Is.True);
            Assert.That((string)json["cliVersion"], Is.EqualTo("1.0.0"));
            Assert.That((bool)json["pipelineInstalled"], Is.True);
            Assert.That((string)json["pipelineVersion"], Is.EqualTo("1.0.1"));

            var features = (JObject)json["features"];
            Assert.That(features.Properties().Select(p => p.Name).ToArray(), Is.EqualTo(new[]
            {
                "coldStart", "openArgs", "cliTest", "cliRun", "cliBuild",
                "assetsInspect", "pipelineReadEval", "playerDebug"
            }));
            Assert.That((bool)features["coldStart"], Is.True);
            Assert.That((bool)features["openArgs"], Is.False);
            Assert.That((bool)features["cliTest"], Is.True);
            Assert.That((bool)features["cliRun"], Is.False);
            Assert.That((bool)features["cliBuild"], Is.True);
            Assert.That((bool)features["assetsInspect"], Is.True);
            Assert.That((bool)features["pipelineReadEval"], Is.False);
            Assert.That((bool)features["playerDebug"], Is.True);

            // Unbound project reports bound=false and all active feature flags false.
            WriteConfig(@"{ ""schemaVersion"": 1, ""enabled"": false, ""cliPath"": ""/usr/local/bin/unity"", ""cliVersion"": ""1.0.0"" }");
            var unboundJson = JObject.FromObject(UnityCliService.GetHealthSummary());
            Assert.That((bool)unboundJson["bound"], Is.False);
            Assert.That((string)unboundJson["cliVersion"], Is.EqualTo(string.Empty));
            Assert.That((bool)unboundJson["features"]["coldStart"], Is.False);
            Assert.That((bool)unboundJson["features"]["assetsInspect"], Is.False);
        }

        [Test]
        public void HealthEndpoint_IncludesUnityCliSummary()
        {
            WriteConfig(@"{ ""schemaVersion"": 1, ""enabled"": true, ""cliPath"": ""/usr/local/bin/unity"", ""cliVersion"": ""1.0.0"", ""features"": { ""assetsInspect"": true } }");

            var jobType = typeof(SkillsHttpServer).GetNestedType("RequestJob", BindingFlags.NonPublic);
            Assert.That(jobType, Is.Not.Null);
            var job = Activator.CreateInstance(jobType, nonPublic: true);
            jobType.GetField("HttpMethod").SetValue(job, "GET");
            jobType.GetField("Path").SetValue(job, "/health");
            jobType.GetField("StatusCode").SetValue(job, 200);

            var processJob = typeof(SkillsHttpServer).GetMethod("ProcessJob", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(processJob, Is.Not.Null);
            processJob.Invoke(null, new[] { job });

            Assert.That((int)jobType.GetField("StatusCode").GetValue(job), Is.EqualTo(200));
            var root = JObject.Parse((string)jobType.GetField("ResponseJson").GetValue(job));
            var unityCli = root["unityCli"] as JObject;
            Assert.That(unityCli, Is.Not.Null);
            Assert.That((bool)unityCli["bound"], Is.True);
            Assert.That((string)unityCli["cliVersion"], Is.EqualTo("1.0.0"));
            Assert.That((bool)unityCli["features"]["assetsInspect"], Is.True);
            Assert.That((bool)unityCli["features"]["pipelineReadEval"], Is.False);
            Assert.That((bool)unityCli["features"]["playerDebug"], Is.False);
        }

        [Test]
        public void ParseDoctorOutput_HandlesPassHardFailRetryableAndMalformed()
        {
            var pass = UnityCliService.ParseDoctorOutput(0, @"{
                ""success"": true,
                ""command"": ""doctor"",
                ""data"": {
                    ""verdict"": ""pass"",
                    ""checks"": [
                        { ""id"": ""license"", ""status"": ""pass"", ""code"": ""LICENSE_OK"" },
                        { ""id"": ""network"", ""status"": ""pass"", ""code"": ""NETWORK_OK"" },
                        { ""id"": ""accelerator"", ""status"": ""info"", ""code"": ""ACCELERATOR_NOT_CONFIGURED"" }
                    ]
                },
                ""errors"": []
            }", "");
            Assert.That(pass.ok, Is.True);
            Assert.That(pass.exitCode, Is.EqualTo(0));
            Assert.That(pass.error, Is.EqualTo(string.Empty));
            StringAssert.Contains("pass", pass.summary);
            StringAssert.Contains("2/3", pass.summary);

            var exit6 = UnityCliService.ParseDoctorOutput(6, @"{
                ""success"": false,
                ""command"": ""doctor"",
                ""data"": {
                    ""verdict"": ""fail"",
                    ""checks"": [
                        { ""id"": ""license"", ""status"": ""fail"", ""code"": ""LICENSE_MISSING"" }
                    ]
                },
                ""errors"": []
            }", "");
            Assert.That(exit6.ok, Is.False);
            Assert.That(exit6.exitCode, Is.EqualTo(6));
            StringAssert.Contains("LICENSE_MISSING", exit6.error);

            var exit7 = UnityCliService.ParseDoctorOutput(7, @"{
                ""success"": false,
                ""command"": ""doctor"",
                ""data"": { ""verdict"": ""fail"", ""checks"": [] },
                ""errors"": [{ ""code"": ""NETWORK_UNREACHABLE"", ""message"": ""Retry later"" }]
            }", "");
            Assert.That(exit7.ok, Is.False);
            Assert.That(exit7.exitCode, Is.EqualTo(7));
            StringAssert.Contains("NETWORK_UNREACHABLE", exit7.error);

            var malformed = UnityCliService.ParseDoctorOutput(0, "not-valid-json", "");
            Assert.That(malformed.ok, Is.False);
            Assert.That(malformed.error, Is.Not.Empty);

            var empty = UnityCliService.ParseDoctorOutput(1, "", "binary crashed");
            Assert.That(empty.ok, Is.False);
            Assert.That(empty.exitCode, Is.EqualTo(1));
            Assert.That(empty.error, Is.EqualTo("binary crashed"));
        }

        [Test]
        public void TryGetVersion_WhenFileMissing_ReturnsNoConcreteError()
        {
            var (success, version, error) = TryGetVersion(Path.Combine(Path.GetTempPath(), $"unity_cli_missing_{Guid.NewGuid()}"));
            Assert.That(success, Is.False);
            Assert.That(error, Is.Null);
        }

        [Test]
        public void TryGetVersion_RealCli_WhenPresent_ReturnsSuccess()
        {
            string found = FindLocalCli();
            if (string.IsNullOrEmpty(found))
            {
                Assert.Ignore("No local Unity CLI found to verify success path.");
                return;
            }

            var (success, version, error) = TryGetVersion(found);
            Assert.That(success, Is.True, $"Expected {found} --version to succeed; error={error}");
            Assert.That(version, Is.Not.Null.And.Not.Empty);
        }

        private static string FindLocalCli()
        {
            string env = Environment.GetEnvironmentVariable("UNITY_CLI_PATH");
            if (!string.IsNullOrEmpty(env) && File.Exists(env))
                return env;

            string pathResolved = TryResolveOnPath("unity");
            if (!string.IsNullOrEmpty(pathResolved) && File.Exists(pathResolved))
                return pathResolved;

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
#if UNITY_EDITOR_WIN
            string fallback = Path.Combine(home, ".unity", "bin", "unity.exe");
#else
            string fallback = Path.Combine(home, ".unity", "bin", "unity");
#endif
            return File.Exists(fallback) ? fallback : null;
        }

        private static string TryResolveOnPath(string name)
        {
            try
            {
#if UNITY_EDITOR_WIN
                var psi = new ProcessStartInfo("where", name)
#else
                var psi = new ProcessStartInfo("which", name)
#endif
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(5000);
                    if (p.ExitCode == 0)
                    {
                        var first = stdout
                            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                            .FirstOrDefault();
                        return first?.Trim();
                    }
                }
            }
            catch { }
            return null;
        }

        [Test]
        [Platform("Unix,Linux,MacOsX")]
        public void TryGetVersion_GlibcStyleStderr_ReturnsIncompatibleSystem()
        {
            string script = Path.Combine(Path.GetTempPath(), $"unity_cli_glibc_{Guid.NewGuid()}.sh");
            File.WriteAllText(script,
                "#!/bin/sh\n" +
                "echo '/lib/x86_64-linux-gnu/libc.so.6: version `GLIBC_2.34\\' not found' >&2\n" +
                "exit 1\n");
            MakeExecutable(script);

            try
            {
                var (success, _, error) = TryGetVersion(script);
                Assert.That(success, Is.False);
                Assert.That(error, Is.EqualTo(UnityCliService.CliErrorIncompatibleSystem));
            }
            finally
            {
                try { File.Delete(script); } catch { }
            }
        }

        [Test]
        [Platform("Unix,Linux,MacOsX")]
        public void TryGetVersion_GenericFailure_ReturnsLaunchFailed()
        {
            string script = Path.Combine(Path.GetTempPath(), $"unity_cli_fail_{Guid.NewGuid()}.sh");
            File.WriteAllText(script,
                "#!/bin/sh\n" +
                "echo 'unknown failure' >&2\n" +
                "exit 1\n");
            MakeExecutable(script);

            try
            {
                var (success, _, error) = TryGetVersion(script);
                Assert.That(success, Is.False);
                Assert.That(error, Is.EqualTo(UnityCliService.CliErrorLaunchFailed));
            }
            finally
            {
                try { File.Delete(script); } catch { }
            }
        }

        [Test]
        [Platform("Unix,Linux,MacOsX")]
        public void TryGetVersion_JsonOutput_ReturnsLaunchFailed()
        {
            AssertProbeOutput("echo '{\"success\":true,\"data\":{\"version\":\"1.0.0-beta.17\"}}'", false, null);
        }

        [Test]
        [Platform("Unix,Linux,MacOsX")]
        public void TryGetVersion_NonVersionOutput_ReturnsLaunchFailed()
        {
            AssertProbeOutput("echo 'Unity Editor 2022.3.40f1'", false, null);
        }

        [Test]
        [Platform("Unix,Linux,MacOsX")]
        public void TryGetVersion_InheritedUnityFormat_IsStrippedFromProbe()
        {
            string previous = Environment.GetEnvironmentVariable("UNITY_FORMAT");
            Environment.SetEnvironmentVariable("UNITY_FORMAT", "json");
            try
            {
                AssertProbeOutput(
                    "if [ -n \"$UNITY_FORMAT\" ] || [ \"$UNITY_NO_UPDATE_CHECK\" != 1 ] || [ \"$UNITY_NO_CLI_INVOKED_TELEMETRY\" != 1 ]; " +
                    "then echo '{\"version\":\"1.0.0-beta.17\"}'; else echo 1.0.0-beta.17; fi",
                    true, "1.0.0-beta.17");
            }
            finally
            {
                Environment.SetEnvironmentVariable("UNITY_FORMAT", previous);
            }
        }

        private static void AssertProbeOutput(string body, bool expectSuccess, string expectVersion)
        {
            string script = Path.Combine(Path.GetTempPath(), $"unity_cli_probe_{Guid.NewGuid()}.sh");
            File.WriteAllText(script, "#!/bin/sh\n" + body + "\nexit 0\n");
            MakeExecutable(script);

            try
            {
                var (success, version, error) = TryGetVersion(script);
                Assert.That(success, Is.EqualTo(expectSuccess), $"error={error}");
                if (expectSuccess)
                    Assert.That(version, Is.EqualTo(expectVersion));
                else
                    Assert.That(error, Is.EqualTo(UnityCliService.CliErrorLaunchFailed));
            }
            finally
            {
                try { File.Delete(script); } catch { }
            }
        }

        private static void MakeExecutable(string path)
        {
            using (var chmod = Process.Start(new ProcessStartInfo("chmod", "+x " + path)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            }))
            {
                chmod.WaitForExit(5000);
            }
        }
    }
}

// Producer:Betsy
