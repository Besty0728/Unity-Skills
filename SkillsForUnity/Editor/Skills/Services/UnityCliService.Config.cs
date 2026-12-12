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
    public static partial class UnityCliService
    {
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
