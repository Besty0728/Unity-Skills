using System;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    /// <summary>
    /// Consumes a short-lived, one-shot bootstrap signal written under Library/UnitySkills/ when an AI agent
    /// adds com.besty.unity-skills to Packages/manifest.json with the user's explicit consent.
    /// The file is always deleted on first read (valid, expired, or corrupt) and never changes the permission mode
    /// (fresh installs remain in the default Auto mode).
    /// </summary>
    internal static class BootstrapAutoStartService
    {
        internal const int SignalSchemaVersion = 1;
        internal const int DefaultTtlSeconds = 900;
        internal const int MaxTtlSeconds = 1800;
        internal const int MaxFutureSkewSeconds = 60;
        internal const string SignalFileName = "bootstrap_autostart.json";

        private const string SessionConsumedKey = "UnitySkills_BootstrapAutoStartConsumed";

        private static string _defaultSignalPath;

        /// <summary>Test-only override to isolate signal file checks in temp directories.</summary>
        internal static string SignalFilePathOverride;

        internal static string SignalFilePath =>
            SignalFilePathOverride ?? (_defaultSignalPath ??= Path.Combine(Application.dataPath, "..", "Library", "UnitySkills", SignalFileName));

        private sealed class BootstrapSignalPayload
        {
            public int schemaVersion;
            public string createdAtUtc;
            public int ttlSeconds;
            public string source;
        }

        /// <summary>
        /// Checks and consumes the one-shot bootstrap auto-start signal at most once per editor session.
        /// Callers must exclude batchmode before invoking.
        /// </summary>
        internal static bool ConsumeBootstrapRequest()
        {
            if (SessionState.GetBool(SessionConsumedKey, false))
                return false;

            string path = SignalFilePath;
            if (!File.Exists(path))
                return false;

            SessionState.SetBool(SessionConsumedKey, true);
            return TryConsumeSignalFile(path, DateTime.UtcNow);
        }

        /// <summary>
        /// Pure file-and-clock seam for tests: reads and immediately deletes <paramref name="path"/>,
        /// returning true only when the payload is schema v1 and within its bounded TTL window.
        /// </summary>
        internal static bool TryConsumeSignalFile(string path, DateTime nowUtc)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return false;

            string raw;
            try
            {
                raw = File.ReadAllText(path, SkillsCommon.Utf8NoBom);
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"Bootstrap auto-start signal unreadable: {ex.Message}");
                TryDeleteFile(path);
                return false;
            }
            finally
            {
                TryDeleteFile(path);
            }

            try
            {
                var payload = JsonConvert.DeserializeObject<BootstrapSignalPayload>(raw);
                if (payload == null || payload.schemaVersion != SignalSchemaVersion)
                    return false;

                if (string.IsNullOrWhiteSpace(payload.createdAtUtc))
                    return false;

                if (!DateTimeOffset.TryParse(
                        payload.createdAtUtc.Trim(),
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                        out var createdAt))
                    return false;

                int ttl = payload.ttlSeconds > 0
                    ? Math.Min(payload.ttlSeconds, MaxTtlSeconds)
                    : DefaultTtlSeconds;

                DateTime referenceUtc = nowUtc.Kind == DateTimeKind.Utc ? nowUtc : nowUtc.ToUniversalTime();
                TimeSpan age = referenceUtc - createdAt.UtcDateTime;
                if (age < TimeSpan.FromSeconds(-MaxFutureSkewSeconds) || age > TimeSpan.FromSeconds(ttl))
                {
                    SkillsLogger.LogVerbose($"Ignored expired or invalid bootstrap auto-start signal (age={age.TotalSeconds:F0}s, ttl={ttl}s).");
                    return false;
                }

                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception)
            {
                // Best effort: session guard still prevents repeated consumption in this session.
            }
        }
    }
}

// Producer:Betsy
