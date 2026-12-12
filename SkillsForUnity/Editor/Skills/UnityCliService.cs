using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnitySkills.Internal;
using PkgInfo = UnityEditor.PackageManager.PackageInfo;

namespace UnitySkills
{
    /// <summary>
    /// Integration service for Unity CLI (the official <c>unity</c> command-line tool, 1.0 GA)
    /// and optional <c>com.unity.pipeline</c> project detection.
    ///
    /// Responsibilities:
    ///  1. Detect whether Unity CLI is installed locally (a background thread runs `unity
    ///     --version`; the result is polled by the UI);
    ///  2. Detect read-only <c>com.unity.pipeline</c> availability from UPM manifest/lock/PackageInfo;
    ///  3. Run non-blocking <c>unity doctor --ci --format json</c> diagnostics in the background;
    ///  4. Read/write the project-level binding config — Library/UnitySkills/cli_config.json
    ///     (machine-local, not checked into git; AI clients also read it at this fixed path
    ///     while the editor is closed, for cold-start gating);
    ///  5. Sync the binding state into RegistryService's global registry and expose cached health summary.
    ///
    /// Zero hard dependency on the CLI: a detection failure only affects the panel display, not any REST skill.
    /// </summary>
    public static class UnityCliService
    {
        public const int ConfigSchemaVersion = 1;
        public const string PipelinePackageId = "com.unity.pipeline";
        private const int DoctorTimeoutMs = 15000;

        // Detection-failure reason constants (values of DetectResult.error). Not written to
        // cli_config.json, used only for runtime/UI diagnostics.
        public const string CliErrorNotFound = "not_found";
        public const string CliErrorNotExecutable = "not_executable";
        public const string CliErrorLaunchFailed = "launch_failed";
        public const string CliErrorIncompatibleSystem = "incompatible_system";

        // ===== Config model (Newtonsoft-serialized; field names are the JSON keys clients read against) =====

        public class CliFeatures
        {
            public bool coldStart        = true;   // cold start / lifecycle management
            public bool openArgs         = true;   // launch via unity open --args
            public bool cliTest          = true;   // unity test headless tests
            public bool cliRun           = false;  // unity run batch execution (explicit opt-in; missing key in old configs = false)
            public bool cliBuild         = false;  // unity build headless build (explicit opt-in; missing key in old configs = false)
            public bool assetsInspect    = false;  // read-only unity assets inspect <.unitypackage> before importing
            public bool pipelineReadEval = false;  // read-only unity command eval probes (zero Domain Reload; writes stay on REST)
            public bool playerDebug      = false;  // unity command --runtime <Player> / --instance <MPPM> inspection
        }

        public class CliConfig
        {
            public int schemaVersion = ConfigSchemaVersion;
            public bool enabled;
            public string cliPath = "";
            public string cliVersion = "";
            public string projectPath = "";
            public string editorVersion = "";
            public string boundAt = "";     // ISO-8601 UTC
            public bool pipelineInstalled;
            public string pipelineVersion = "";
            public CliFeatures features = new CliFeatures();
        }

        public sealed class PipelineStatus
        {
            public bool installed;
            public string version = "";
            public bool supportedByEditor;
        }

        public sealed class DoctorResult
        {
            public bool ok;
            public int exitCode;
            public string summary = "";
            public string error = "";
        }

        public sealed class CliHealthSummary
        {
            public bool bound;
            public string cliVersion = "";
            public bool pipelineInstalled;
            public string pipelineVersion = "";
            public CliFeatures features = new CliFeatures();
        }

        // ===== Detection result (written by a background thread, polled by the main-thread UI) =====

        public class DetectResult
        {
            public bool found;
            public string cliPath = "";
            public string version = "";
            public string error = "";
        }

        private static volatile bool _detecting;
        private static volatile DetectResult _lastResult;
        private static volatile bool _doctorRunning;
        private static volatile DoctorResult _lastDoctorResult;
        private static volatile PipelineStatus _cachedPipeline;

        /// <summary>Raised when cli_config.json changes so /health snapshots can refresh immediately.</summary>
        public static event Action OnConfigChanged;

        /// <summary>Whether a detection is currently running in the background.</summary>
        public static bool IsDetecting => _detecting;

        /// <summary>The most recent detection result; null if never detected. The UI polls this via EditorUiScheduler.RepeatSafe.</summary>
        public static DetectResult LastResult => _lastResult;

        /// <summary>Whether `unity doctor --ci --format json` is currently running in the background.</summary>
        public static bool IsDoctorRunning => _doctorRunning;

        /// <summary>The most recent doctor result; null if never run.</summary>
        public static DoctorResult LastDoctorResult => _lastDoctorResult;

        /// <summary>Whether com.unity.pipeline is supported by the running Unity Editor version (Unity 6+).</summary>
        public static bool IsPipelineSupportedByEditor
        {
            get
            {
#if UNITY_6000_0_OR_NEWER
                return true;
#else
                return false;
#endif
            }
        }

        // ===== Paths (captured on the main thread during static init; background threads only read the cached values) =====

        private static readonly string ConfigDir =
            Path.Combine(Application.dataPath, "../Library/UnitySkills");
        private static readonly string ConfigFile =
            Path.Combine(ConfigDir, "cli_config.json");
        private static readonly string ProjectRoot =
            Directory.GetParent(Application.dataPath).FullName;

        private static CliConfig _cached;

        // What `unity --version` prints: a bare semver such as 1.0.0-beta.17 (or 1.0.0 once a stable ships).
        // Anything else is not the Unity CLI: a JSON document (UNITY_FORMAT=json) or another executable named `unity`.
        private static readonly Regex VersionPattern = new Regex(
            @"^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.\-]+)?$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        // ===== Detection =====

        /// <summary>
        /// Detects Unity CLI on a background thread. Probe order: user-specified path → path
        /// from the bound config → PATH (via a login shell, since macOS GUI processes don't
        /// inherit the shell PATH) → common install locations.
        /// Writes <see cref="LastResult"/> when done, with no callback (the UI polls instead, to
        /// avoid touching Unity APIs across threads).
        /// </summary>
        public static void DetectAsync(string userPath = null)
        {
            if (_detecting) return;
            _detecting = true;

            string configuredPath = LoadConfig()?.cliPath;

            var t = new Thread(() =>
            {
                var result = new DetectResult();
                try
                {
                    string lastConcreteError = null;
                    foreach (var candidate in EnumerateCandidates(userPath, configuredPath))
                    {
                        if (string.IsNullOrEmpty(candidate)) continue;
                        var attempt = TryGetVersion(candidate);
                        if (attempt.success)
                        {
                            result.found = true;
                            result.cliPath = candidate;
                            result.version = attempt.version;
                            break;
                        }
                        // Record the specific reason for the last "the file was found but launch
                        // failed" case; if a candidate simply doesn't exist, keep the more specific error instead.
                        if (attempt.error != null)
                            lastConcreteError = attempt.error;
                    }
                    if (!result.found)
                        result.error = lastConcreteError ?? CliErrorNotFound;
                }
                catch (Exception ex)
                {
                    result.error = ex.Message;
                }
                _lastResult = result;
                _detecting = false;
            });
            t.IsBackground = true;
            t.Start();
        }

        private static IEnumerable<string> EnumerateCandidates(string userPath, string configuredPath)
        {
            if (!string.IsNullOrEmpty(userPath)) yield return userPath;
            if (!string.IsNullOrEmpty(configuredPath)) yield return configuredPath;

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
#if UNITY_EDITOR_WIN
            // UNITY_CLI_HOME is the install root of the official installer (binary at <root>\bin\unity.exe);
            // the default root is %LOCALAPPDATA%\Unity. A freshly installed CLI is often not on this process's PATH yet.
            string cliHome = Environment.GetEnvironmentVariable("UNITY_CLI_HOME");
            if (!string.IsNullOrEmpty(cliHome))
                yield return Path.Combine(cliHome, "bin", "unity.exe");
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            yield return Path.Combine(home, ".unity", "bin", "unity.exe");
            yield return ShellCommandResolver.Resolve("where unity", winWhere: true);
            yield return Path.Combine(localAppData, "Unity", "bin", "unity.exe");
            yield return Path.Combine(localAppData, "Unity", "cli", "unity.exe");
            yield return "unity.exe";
#else
            // The official install.sh's default install location (its PATH injection goes
            // through .zshrc's `. ~/.unity/env`, which a GUI process can't pick up, so this
            // directory must be probed directly)
            yield return Path.Combine(home, ".unity", "bin", "unity");
            yield return ShellCommandResolver.Resolve("command -v unity", winWhere: false);
            yield return Path.Combine(home, ".local", "bin", "unity");
            yield return "/usr/local/bin/unity";
            yield return "/opt/homebrew/bin/unity";
            yield return "unity";
#endif
        }

        private readonly struct VersionAttempt
        {
            public readonly bool success;
            public readonly string version;
            public readonly string error;
            public VersionAttempt(bool success, string version = "", string error = null)
            {
                this.success = success;
                this.version = version ?? "";
                this.error = error;
            }
        }

        /// <summary>Runs `&lt;path&gt; --version` to verify it's executable and get the version number; returns the specific failure reason.</summary>
        /// <remarks>
        /// Starts async stdout/stderr reads before WaitForExit, to avoid a deadlock from the
        /// child process's output filling the pipe buffer.
        /// Only suitable for probes with tiny output like `--version`; not for commands that may produce a lot of log output.
        /// </remarks>
        private static VersionAttempt TryGetVersion(string cliPath)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = cliPath,
                    Arguments = "--version",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                // UNITY_FORMAT / HUB_FORMAT (e.g. json) would turn the bare version string into a JSON document;
                // a version probe must not add a usage ping or an update check either.
                psi.EnvironmentVariables.Remove("UNITY_FORMAT");
                psi.EnvironmentVariables.Remove("HUB_FORMAT");
                psi.EnvironmentVariables["UNITY_NO_CLI_INVOKED_TELEMETRY"] = "1";
                psi.EnvironmentVariables["UNITY_NO_UPDATE_CHECK"] = "1";
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    // Start the async reads first, to prevent WaitForExit from hanging forever due to a full pipe buffer.
                    var stdoutTask = p.StandardOutput.ReadToEndAsync();
                    var stderrTask = p.StandardError.ReadToEndAsync();

                    if (!p.WaitForExit(8000)) { try { p.Kill(); } catch { } return new VersionAttempt(false, error: CliErrorLaunchFailed); }

                    string stdout = stdoutTask.Result;
                    string stderr = stderrTask.Result;

                    if (p.ExitCode != 0)
                    {
                        if (LooksLikeGlibcError(stderr) || LooksLikeGlibcError(stdout))
                            return new VersionAttempt(false, error: CliErrorIncompatibleSystem);
                        return new VersionAttempt(false, error: CliErrorLaunchFailed);
                    }
                    string version = (stdout ?? "").Trim();
                    if (!VersionPattern.IsMatch(version))
                        return new VersionAttempt(false, error: CliErrorLaunchFailed);
                    return new VersionAttempt(true, version);
                }
            }
            catch (System.ComponentModel.Win32Exception w32)
            {
                // NativeErrorCode is more reliable than Message: Mono's wording ("Cannot find the
                // specified file" / "Access denied") differs from .NET Framework's, and varies by locale.
                // 2 = ERROR_FILE_NOT_FOUND / ENOENT, 3 = ERROR_PATH_NOT_FOUND, 5 = ERROR_ACCESS_DENIED / EACCES, 13 = EACCES (POSIX).
                switch (w32.NativeErrorCode)
                {
                    // File doesn't exist or isn't found on PATH: not a "launch failure" — let probing continue to the next candidate.
                    case 2:
                    case 3:
                        return new VersionAttempt(false);
                    case 5:
                    case 13:
                        return new VersionAttempt(false, error: CliErrorNotExecutable);
                    default:
                        // Unknown errno: fall back to message matching, covering the different wording across Mono / .NET / each platform.
                        return ClassifyByMessage(w32.Message);
                }
            }
            catch (FileNotFoundException)
            {
                return new VersionAttempt(false);
            }
            catch (UnauthorizedAccessException)
            {
                return new VersionAttempt(false, error: CliErrorNotExecutable);
            }
            catch (Exception ex)
            {
                return ClassifyByMessage(ex.Message);
            }
        }

        /// <summary>Fallback classification when no errno is available: distinguishes "doesn't exist", "not executable", and other launch failures by the exception's wording.</summary>
        private static VersionAttempt ClassifyByMessage(string message)
        {
            string msg = (message ?? "").ToLowerInvariant();
            if (msg.Contains("no such file") || msg.Contains("cannot find") || msg.Contains("not found"))
                return new VersionAttempt(false);
            if (msg.Contains("permission denied") || msg.Contains("access denied") || msg.Contains("access is denied"))
                return new VersionAttempt(false, error: CliErrorNotExecutable);
            return new VersionAttempt(false, error: CliErrorLaunchFailed);
        }

        private static bool LooksLikeGlibcError(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.ToLowerInvariant();
            return t.Contains("glibc") || t.Contains("libc.so") || t.Contains("version `glib");
        }

        // ===== Doctor diagnostics (background non-blocking) =====

        /// <summary>
        /// Runs `&lt;cliPath&gt; doctor --ci --format json` in the background with non-interactive env vars
        /// and a 15-second timeout. Writes <see cref="LastDoctorResult"/> when done for UI polling.
        /// </summary>
        public static void RunDoctorAsync(string cliPathOverride = null)
        {
            if (_doctorRunning) return;

            string cliPath = !string.IsNullOrEmpty(cliPathOverride)
                ? cliPathOverride
                : (_lastResult != null && _lastResult.found && !string.IsNullOrEmpty(_lastResult.cliPath)
                    ? _lastResult.cliPath
                    : LoadConfig()?.cliPath);

            if (string.IsNullOrEmpty(cliPath))
            {
                _lastDoctorResult = new DoctorResult
                {
                    ok = false,
                    exitCode = -1,
                    summary = "",
                    error = CliErrorNotFound
                };
                return;
            }

            _doctorRunning = true;
            string workingDir = Directory.Exists(ProjectRoot) ? ProjectRoot : "";

            var t = new Thread(() =>
            {
                DoctorResult result;
                try
                {
                    result = RunDoctorProcess(cliPath, workingDir);
                }
                catch (Exception ex)
                {
                    result = new DoctorResult
                    {
                        ok = false,
                        exitCode = -1,
                        summary = "",
                        error = ex.Message
                    };
                }
                _lastDoctorResult = result;
                _doctorRunning = false;
            });
            t.IsBackground = true;
            t.Start();
        }

        private static DoctorResult RunDoctorProcess(string cliPath, string workingDir)
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = cliPath,
                Arguments = "doctor --ci --format json",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            if (!string.IsNullOrEmpty(workingDir))
                psi.WorkingDirectory = workingDir;

            psi.EnvironmentVariables.Remove("HUB_FORMAT");
            psi.EnvironmentVariables["UNITY_FORMAT"] = "json";
            psi.EnvironmentVariables["UNITY_NON_INTERACTIVE"] = "1";
            psi.EnvironmentVariables["UNITY_NO_UPDATE_CHECK"] = "1";
            psi.EnvironmentVariables["UNITY_NO_CLI_INVOKED_TELEMETRY"] = "1";
            psi.EnvironmentVariables["UNITY_NO_AGENT_HINTS"] = "1";
            psi.EnvironmentVariables["UNITY_NO_PAGER"] = "1";
            psi.EnvironmentVariables["UNITY_NO_CRASH_REPORT"] = "1";
            psi.EnvironmentVariables["UNITY_NO_BANNER"] = "1";

            using (var p = System.Diagnostics.Process.Start(psi))
            {
                var stdoutTask = p.StandardOutput.ReadToEndAsync();
                var stderrTask = p.StandardError.ReadToEndAsync();

                if (!p.WaitForExit(DoctorTimeoutMs))
                {
                    try { p.Kill(); } catch { }
                    return new DoctorResult
                    {
                        ok = false,
                        exitCode = -1,
                        summary = "",
                        error = "Doctor timed out after 15s"
                    };
                }

                string stdout = stdoutTask.Wait(2000) ? stdoutTask.Result : "";
                string stderr = stderrTask.Wait(2000) ? stderrTask.Result : "";
                return ParseDoctorOutput(p.ExitCode, stdout, stderr);
            }
        }

        internal static DoctorResult ParseDoctorOutput(int exitCode, string stdout, string stderr)
        {
            string trimmedErr = (stderr ?? "").Trim();
            if (string.IsNullOrWhiteSpace(stdout))
            {
                return new DoctorResult
                {
                    ok = false,
                    exitCode = exitCode,
                    summary = "",
                    error = !string.IsNullOrEmpty(trimmedErr)
                        ? trimmedErr
                        : $"Empty doctor output (exit {exitCode})"
                };
            }

            JObject root;
            try
            {
                root = JObject.Parse(stdout.Trim());
            }
            catch (Exception ex)
            {
                return new DoctorResult
                {
                    ok = false,
                    exitCode = exitCode,
                    summary = "",
                    error = !string.IsNullOrEmpty(trimmedErr)
                        ? trimmedErr
                        : $"Malformed doctor JSON (exit {exitCode}): {ex.Message}"
                };
            }

            var data = root["data"] as JObject;
            var errorsArray = root["errors"] as JArray;
            if (data == null && errorsArray == null)
            {
                return new DoctorResult
                {
                    ok = false,
                    exitCode = exitCode,
                    summary = "",
                    error = !string.IsNullOrEmpty(trimmedErr)
                        ? trimmedErr
                        : $"Malformed doctor payload (exit {exitCode})"
                };
            }

            bool? successFlag = root["success"]?.Value<bool?>();
            string verdict = data?["verdict"]?.Value<string>() ?? "";
            var checks = data?["checks"] as JArray;

            int totalChecks = 0;
            int passedChecks = 0;
            var failedChecks = new List<string>();
            if (checks != null)
            {
                totalChecks = checks.Count;
                foreach (var token in checks)
                {
                    if (!(token is JObject chk)) continue;
                    string status = chk["status"]?.Value<string>() ?? "";
                    if (string.Equals(status, "pass", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(status, "info", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(status, "skip", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(status, "pass", StringComparison.OrdinalIgnoreCase))
                            passedChecks++;
                        continue;
                    }

                    string id = chk["id"]?.Value<string>() ?? "";
                    string code = chk["code"]?.Value<string>() ?? "";
                    string msg = chk["message"]?.Value<string>() ?? "";
                    string label = !string.IsNullOrEmpty(code) ? code : (!string.IsNullOrEmpty(id) ? id : msg);
                    if (!string.IsNullOrEmpty(label))
                        failedChecks.Add(label);
                }
            }

            var errorMessages = new List<string>();
            if (errorsArray != null)
            {
                foreach (var errToken in errorsArray)
                {
                    if (errToken is JObject errObj)
                    {
                        string code = errObj["code"]?.Value<string>() ?? "";
                        string msg = errObj["message"]?.Value<string>() ?? "";
                        string combined = !string.IsNullOrEmpty(code) && !string.IsNullOrEmpty(msg)
                            ? $"{code}: {msg}"
                            : (!string.IsNullOrEmpty(code) ? code : msg);
                        if (!string.IsNullOrEmpty(combined))
                            errorMessages.Add(combined);
                    }
                    else if (errToken != null)
                    {
                        string s = errToken.ToString().Trim();
                        if (!string.IsNullOrEmpty(s))
                            errorMessages.Add(s);
                    }
                }
            }

            bool ok = exitCode == 0
                && successFlag != false
                && !string.Equals(verdict, "fail", StringComparison.OrdinalIgnoreCase);

            string verdictLabel = !string.IsNullOrEmpty(verdict) ? verdict : (ok ? "pass" : "fail");
            string summary = totalChecks > 0
                ? (ok
                    ? $"{verdictLabel} ({passedChecks}/{totalChecks} checks)"
                    : $"{verdictLabel} (exit {exitCode}, {failedChecks.Count} failed)")
                : (ok ? verdictLabel : $"{verdictLabel} (exit {exitCode})");

            string error = "";
            if (!ok)
            {
                if (failedChecks.Count > 0)
                    error = string.Join(", ", failedChecks);
                else if (errorMessages.Count > 0)
                    error = string.Join("; ", errorMessages);
                else if (!string.IsNullOrEmpty(trimmedErr))
                    error = trimmedErr;
                else if (exitCode == 6)
                    error = "Preflight check failed (exit 6)";
                else if (exitCode == 7)
                    error = "Retryable preflight failure (exit 7)";
                else
                    error = $"Doctor exited with code {exitCode}";
            }

            return new DoctorResult
            {
                ok = ok,
                exitCode = exitCode,
                summary = summary,
                error = error
            };
        }

        // ===== Pipeline detection (read-only) =====

        /// <summary>
        /// Pure read-only detection of <c>com.unity.pipeline</c> from <c>Packages/manifest.json</c>,
        /// <c>Packages/packages-lock.json</c>, and Unity's resolved <see cref="PkgInfo"/> without network calls.
        /// </summary>
        public static PipelineStatus DetectPipeline()
        {
            string manifestJson = ReadTextIfExists(Path.Combine(ProjectRoot, "Packages", "manifest.json"));
            string lockJson = ReadTextIfExists(Path.Combine(ProjectRoot, "Packages", "packages-lock.json"));
            string resolvedVersion = TryResolvePipelinePackageInfoVersion();
            var status = DetectPipelineFromJson(manifestJson, lockJson, resolvedVersion);
            _cachedPipeline = status;
            return status;
        }

        /// <summary>Returns the cached pipeline status, or runs <see cref="DetectPipeline"/> if not cached yet.</summary>
        public static PipelineStatus GetPipelineStatus(bool refresh = false)
        {
            if (!refresh && _cachedPipeline != null)
                return _cachedPipeline;
            return DetectPipeline();
        }

        /// <summary>
        /// Refreshes <see cref="PipelineStatus"/> and, if <c>cli_config.json</c> exists and its stored
        /// <c>pipelineInstalled</c> / <c>pipelineVersion</c> changed, updates it atomically.
        /// </summary>
        public static PipelineStatus SyncPipelineStatus()
        {
            var pipeline = DetectPipeline();
            var cfg = LoadConfig();
            if (cfg != null)
            {
                string nextVersion = pipeline.version ?? "";
                if (cfg.pipelineInstalled != pipeline.installed
                    || !string.Equals(cfg.pipelineVersion ?? "", nextVersion, StringComparison.Ordinal))
                {
                    cfg.pipelineInstalled = pipeline.installed;
                    cfg.pipelineVersion = nextVersion;
                    SaveConfig(cfg);
                }
            }
            return pipeline;
        }

        internal static PipelineStatus DetectPipelineFromJson(
            string manifestJson,
            string lockJson,
            string resolvedPackageInfoVersion = null)
        {
            bool inManifest = false;
            string manifestVer = null;

            if (!string.IsNullOrWhiteSpace(manifestJson))
            {
                try
                {
                    var root = JObject.Parse(manifestJson);
                    if (root["dependencies"] is JObject deps)
                    {
                        foreach (var prop in deps.Properties())
                        {
                            if (!string.Equals(prop.Name, PipelinePackageId, StringComparison.OrdinalIgnoreCase))
                                continue;
                            inManifest = true;
                            string raw = prop.Value?.Type == JTokenType.String ? prop.Value.Value<string>() : null;
                            manifestVer = AdvisoryRouter.ExtractSemver(raw);
                            break;
                        }
                    }
                }
                catch
                {
                    // Ignore malformed manifest.json; degrade gracefully.
                }
            }

            bool inLock = false;
            string lockVer = null;
            if (!string.IsNullOrWhiteSpace(lockJson))
            {
                try
                {
                    var root = JObject.Parse(lockJson);
                    if (root["dependencies"] is JObject deps)
                    {
                        foreach (var prop in deps.Properties())
                        {
                            if (!string.Equals(prop.Name, PipelinePackageId, StringComparison.OrdinalIgnoreCase))
                                continue;
                            if (prop.Value is JObject depObj)
                            {
                                inLock = true;
                                string rawVersion = depObj["version"]?.Type == JTokenType.String
                                    ? depObj["version"].Value<string>()
                                    : null;
                                lockVer = AdvisoryRouter.ExtractSemver(rawVersion);
                            }
                            break;
                        }
                    }
                }
                catch
                {
                    // Ignore malformed packages-lock.json; degrade gracefully.
                }
            }

            string resolvedVer = null;
            if (!string.IsNullOrWhiteSpace(resolvedPackageInfoVersion))
            {
                resolvedVer = AdvisoryRouter.ExtractSemver(resolvedPackageInfoVersion)
                    ?? resolvedPackageInfoVersion.Trim();
            }

            bool installed = inManifest || inLock || !string.IsNullOrEmpty(resolvedVer);
            string version = !string.IsNullOrEmpty(resolvedVer)
                ? resolvedVer
                : (!string.IsNullOrEmpty(lockVer)
                    ? lockVer
                    : (!string.IsNullOrEmpty(manifestVer) ? manifestVer : ""));

            return new PipelineStatus
            {
                installed = installed,
                version = installed ? (version ?? "") : "",
                supportedByEditor = IsPipelineSupportedByEditor
            };
        }

        private static string TryResolvePipelinePackageInfoVersion()
        {
            try
            {
                var cached = PackageManagerHelper.InstalledPackages;
                if (cached != null && cached.TryGetValue(PipelinePackageId, out var pkg) && !string.IsNullOrEmpty(pkg?.version))
                    return pkg.version;

                var info = PkgInfo.FindForAssetPath("Packages/" + PipelinePackageId);
                if (info != null && string.Equals(info.name, PipelinePackageId, StringComparison.OrdinalIgnoreCase))
                    return info.version;
            }
            catch
            {
                // Ignore if PackageInfo lookup is unavailable.
            }
            return null;
        }

        private static string ReadTextIfExists(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
            }
            catch
            {
                return null;
            }
        }

        // ===== Config read/write =====

        /// <summary>Reads the project binding config; returns null if the file doesn't exist or is corrupt. The result is cached and invalidated after Bind/Unbind.</summary>
        public static CliConfig LoadConfig()
        {
            if (_cached != null) return _cached;
            try
            {
                if (!File.Exists(ConfigFile)) return null;
                _cached = JsonConvert.DeserializeObject<CliConfig>(File.ReadAllText(ConfigFile));
                return _cached;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning($"Failed to read cli_config.json: {ex.Message}");
                return null;
            }
        }

        /// <summary>Whether the current project is bound and Unity CLI is enabled.</summary>
        public static bool IsBound
        {
            get
            {
                var cfg = LoadConfig();
                return cfg != null && cfg.enabled && !string.IsNullOrEmpty(cfg.cliPath);
            }
        }

        /// <summary>Binds the current project: writes cli_config.json and syncs the registry. Preserves existing feature toggles.</summary>
        public static void Bind(string cliPath, string cliVersion)
        {
            var cfg = LoadConfig() ?? new CliConfig();
            var pipeline = DetectPipeline();
            cfg.schemaVersion = ConfigSchemaVersion;
            cfg.enabled = true;
            cfg.cliPath = cliPath ?? "";
            cfg.cliVersion = cliVersion ?? "";
            cfg.projectPath = ProjectRoot;
            cfg.editorVersion = Application.unityVersion;
            cfg.boundAt = DateTime.UtcNow.ToString("o");
            cfg.pipelineInstalled = pipeline.installed;
            cfg.pipelineVersion = pipeline.version ?? "";
            SaveConfig(cfg);
            RegistryService.UpdateCliBinding(true, cfg.cliPath);
            SkillsLogger.Log($"Unity CLI bound: {cfg.cliPath} ({cfg.cliVersion})");
        }

        /// <summary>Unbinds: enabled=false (keeps the path to make rebinding easy), and clears the registry marker.</summary>
        public static void Unbind()
        {
            var cfg = LoadConfig();
            if (cfg == null) return;
            cfg.enabled = false;
            SaveConfig(cfg);
            RegistryService.UpdateCliBinding(false, null);
            SkillsLogger.Log("Unity CLI unbound.");
        }

        /// <summary>Updates a single feature toggle and saves it (called directly by the panel's Toggle).</summary>
        public static void SetFeature(Action<CliFeatures> mutate)
        {
            var cfg = LoadConfig();
            if (cfg == null) return;
            if (cfg.features == null) cfg.features = new CliFeatures();
            mutate(cfg.features);
            var pipeline = DetectPipeline();
            cfg.pipelineInstalled = pipeline.installed;
            cfg.pipelineVersion = pipeline.version ?? "";
            SaveConfig(cfg);
        }

        private static void SaveConfig(CliConfig cfg)
        {
            try
            {
                if (!Directory.Exists(ConfigDir)) Directory.CreateDirectory(ConfigDir);
                LibraryStateFile.WriteAllText(ConfigFile, JsonConvert.SerializeObject(cfg, Formatting.Indented));
                _cached = cfg;
                OnConfigChanged?.Invoke();
            }
            catch (Exception ex)
            {
                SkillsLogger.LogError($"Failed to write cli_config.json: {ex.Message}");
            }
        }

        /// <summary>
        /// Pure read-only summary for <c>GET /health</c> (<c>unityCli</c> field).
        /// Reads cached config + cached/file-based pipeline status with zero subprocess spawns.
        /// </summary>
        public static CliHealthSummary GetHealthSummary()
        {
            var cfg = LoadConfig();
            var pipeline = GetPipelineStatus(refresh: false);
            return BuildHealthSummary(cfg, pipeline);
        }

        /// <summary>
        /// Snapshot-safe variant for background health builders: uses cached config and cached pipeline status
        /// without invoking Unity PackageManager APIs.
        /// </summary>
        internal static CliHealthSummary GetCachedHealthSummary()
        {
            var cfg = LoadConfig();
            var pipeline = _cachedPipeline ?? new PipelineStatus
            {
                installed = cfg != null && cfg.pipelineInstalled,
                version = cfg?.pipelineVersion ?? "",
                supportedByEditor = IsPipelineSupportedByEditor
            };
            return BuildHealthSummary(cfg, pipeline);
        }

        private static CliHealthSummary BuildHealthSummary(CliConfig cfg, PipelineStatus pipeline)
        {
            bool bound = cfg != null && cfg.enabled && !string.IsNullOrEmpty(cfg.cliPath);
            var src = bound ? (cfg.features ?? new CliFeatures()) : null;
            return new CliHealthSummary
            {
                bound = bound,
                cliVersion = bound ? (cfg.cliVersion ?? "") : "",
                pipelineInstalled = pipeline != null && pipeline.installed,
                pipelineVersion = pipeline != null ? (pipeline.version ?? "") : "",
                features = src != null
                    ? new CliFeatures
                    {
                        coldStart = src.coldStart,
                        openArgs = src.openArgs,
                        cliTest = src.cliTest,
                        cliRun = src.cliRun,
                        cliBuild = src.cliBuild,
                        assetsInspect = src.assetsInspect,
                        pipelineReadEval = src.pipelineReadEval,
                        playerDebug = src.playerDebug
                    }
                    : new CliFeatures
                    {
                        coldStart = false,
                        openArgs = false,
                        cliTest = false,
                        cliRun = false,
                        cliBuild = false,
                        assetsInspect = false,
                        pipelineReadEval = false,
                        playerDebug = false
                    }
            };
        }

        /// <summary>For RegistryService.Register to read the binding state (without triggering detection).</summary>
        public static void GetRegistryBinding(out bool bound, out string cliPath)
        {
            var cfg = LoadConfig();
            bound = cfg != null && cfg.enabled && !string.IsNullOrEmpty(cfg.cliPath);
            cliPath = bound ? cfg.cliPath : null;
        }

        // ===== Cold-start auto server start =====

        /// <summary>The marker AI passes via --args when cold-starting through Unity CLI.</summary>
        public const string ColdStartArg = "-unityskills-coldstart";

        private const string ColdStartConsumedKey = "UnitySkills_CliColdStartConsumed";

        /// <summary>
        /// Whether this editor session was cold-started by Unity CLI and should auto-start the
        /// server. Conditions: the command line contains <see cref="ColdStartArg"/> + the project
        /// is bound + the coldStart toggle is on.
        /// Returns true only once per editor session (SessionState remembers consumption across
        /// Domain Reload), so a user who manually stops the server mid-session isn't force-started
        /// again by every subsequent reload.
        /// </summary>
        public static bool ConsumeColdStartRequest()
        {
            if (UnityEditor.SessionState.GetBool(ColdStartConsumedKey, false)) return false;
            UnityEditor.SessionState.SetBool(ColdStartConsumedKey, true);

            bool hasArg = false;
            foreach (var arg in Environment.GetCommandLineArgs())
                if (string.Equals(arg, ColdStartArg, StringComparison.OrdinalIgnoreCase)) { hasArg = true; break; }
            if (!hasArg) return false;

            var cfg = LoadConfig();
            return cfg != null && cfg.enabled
                && (cfg.features == null || cfg.features.coldStart);
        }
    }
}

// Producer:Betsy
