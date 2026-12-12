using UnityEngine;
using UnityEditor;
using UnityEditorInternal;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using UnityEngine.SceneManagement;
using Newtonsoft.Json;

namespace UnitySkills.Internal
{
    internal static class FindHelper
    {
        internal static T[] FindAll<T>(bool includeInactive = false) where T : Object
        {
#if UNITY_6000_4_OR_NEWER
            return includeInactive
                ? Object.FindObjectsByType<T>(FindObjectsInactive.Include)
                : Object.FindObjectsByType<T>(FindObjectsInactive.Exclude);
#elif UNITY_6000_0_OR_NEWER || UNITY_2022_2_OR_NEWER
            return includeInactive
                ? Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                : Object.FindObjectsByType<T>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
#else
            return includeInactive
                ? Resources.FindObjectsOfTypeAll<T>()
                : Object.FindObjectsOfType<T>();
#endif
        }

        internal static Object[] FindAll(System.Type type, bool includeInactive = false)
        {
            if (type == null)
                return System.Array.Empty<Object>();

#if UNITY_6000_4_OR_NEWER
            return includeInactive
                ? Object.FindObjectsByType(type, FindObjectsInactive.Include)
                : Object.FindObjectsByType(type, FindObjectsInactive.Exclude);
#elif UNITY_6000_0_OR_NEWER || UNITY_2022_2_OR_NEWER
            return includeInactive
                ? Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.None)
                : Object.FindObjectsByType(type, FindObjectsInactive.Exclude, FindObjectsSortMode.None);
#else
            return includeInactive
                ? Resources.FindObjectsOfTypeAll(type)
                : Object.FindObjectsOfType(type);
#endif
        }
    }
}

namespace UnitySkills
{
    /// <summary>
    /// Parameter validation helpers: return an error object on failure, null when valid.
    /// </summary>
    public static class Validate
    {
        // Parameter errors from every skill across the whole package funnel through these few helper methods,
        // which is why the structured fields added here give hundreds of skills a precise errorCode and a
        // usable retryStrategy without touching their own code.
        // SkillRouter's TryGetErrorContext reads them as-is; SkillErrorClassifier only fills in what's missing.

        private static object MissingParam(string message, string paramName) => new
        {
            error = message,
            errorCode = SkillErrorCode.MissingParam.ToWireString(),
            retryStrategy = SkillErrorResponse.RetryFixAndRetry,
            suggestedFixes = new[]
            {
                new
                {
                    action = "fix_param",
                    skill = "POST /skill/<name>?mode=dryRun",
                    reason = $"Pass '{paramName}'. dryRun returns the full parameter schema without executing."
                }
            }
        };

        private static object InvalidParam(string message, string reason) => new
        {
            error = message,
            errorCode = SkillErrorCode.SemanticInvalid.ToWireString(),
            retryStrategy = SkillErrorResponse.RetryFixAndRetry,
            suggestedFixes = new[]
            {
                new { action = "fix_param", reason }
            }
        };

        /// <summary>
        /// Checks whether a string parameter was provided. Returns an error object if empty, null if valid.
        /// Usage: if (Validate.Required(x, "x") is object err) return err;
        /// </summary>
        public static object Required(string value, string paramName) =>
            string.IsNullOrEmpty(value) ? MissingParam($"{paramName} is required", paramName) : null;

        /// <summary>
        /// The nullable-value-type version of <see cref="Required(string,string)"/>, for setters whose payload is a number.
        ///
        /// <para>A parameter declared as <c>float x = 1f</c> can't tell "the caller passed 1" apart from "the
        /// caller passed nothing", so omitting it silently overwrites the object with the CLR default value while
        /// the response still reports success. Changing it to <c>float? x = null</c> paired with a
        /// <c>RequiresInput</c> entry makes the schema mark it required and dryRun reject an empty request body,
        /// and this guard is what catches the class of calls made directly in-process.</para>
        /// </summary>
        public static object Required<T>(T? value, string paramName) where T : struct =>
            value.HasValue ? null : MissingParam($"{paramName} is required", paramName);

        /// <summary>
        /// Checks that a JSON array parameter was provided and is non-empty.
        /// Usage: if (Validate.RequiredJsonArray(items, "items") is object err) return err;
        /// </summary>
        public static object RequiredJsonArray(string jsonArray, string paramName)
        {
            if (string.IsNullOrEmpty(jsonArray))
                return MissingParam($"{paramName} is required", paramName);
            var trimmed = jsonArray.Trim();
            if (trimmed == "[]" || trimmed == "null")
                return InvalidParam($"{paramName} must be a non-empty array",
                    $"'{paramName}' is a JSON array string — send at least one element, e.g. [\"first\"].");
            return null;
        }

        /// <summary>
        /// Validates that a numeric value falls within a closed interval.
        /// Usage: if (Validate.InRange(count, 1, 100, "count") is object err) return err;
        /// </summary>
        public static object InRange(float value, float min, float max, string paramName)
        {
            if (value < min || value > max)
                return InvalidParam($"{paramName} must be between {min} and {max}, got {value}",
                    $"Clamp '{paramName}' into [{min}, {max}] and retry.");
            return null;
        }

        /// <summary>
        /// Validates that an integer falls within a closed interval.
        /// </summary>
        public static object InRange(int value, int min, int max, string paramName)
        {
            if (value < min || value > max)
                return InvalidParam($"{paramName} must be between {min} and {max}, got {value}",
                    $"Clamp '{paramName}' into [{min}, {max}] and retry.");
            return null;
        }

        /// <summary>
        /// Validates asset path safety: blocks path traversal, and restricts to under Assets/ or Packages/.
        /// Usage: if (Validate.SafePath(path, "path") is object err) return err;
        /// </summary>
        public static object SafePath(string path, string paramName, bool isDelete = false)
        {
            if (string.IsNullOrEmpty(path))
                return MissingParam($"{paramName} is required", paramName);

            var normalized = path.Replace('\\', '/');
            while (normalized.Contains("//")) normalized = normalized.Replace("//", "/");
            if (normalized.StartsWith("./")) normalized = normalized.Substring(2);

            // Block path traversal.
            if (normalized.Contains(".."))
                return InvalidParam($"Path traversal not allowed: {path}",
                    "Send a normalized project-relative path with no '..' segments.");

            // Restrict to under Assets/ or Packages/.
            if (!normalized.StartsWith("Assets/") && !normalized.StartsWith("Packages/") &&
                normalized != "Assets" && normalized != "Packages")
                return InvalidParam($"Path must start with Assets/ or Packages/: {path}",
                    "Paths are project-relative: prefix with 'Assets/' (or 'Packages/'), not an absolute disk path.");

            // Forbid deleting the root folder.
            if (isDelete && (normalized == "Assets" || normalized == "Assets/" ||
                            normalized == "Packages" || normalized == "Packages/"))
                return InvalidParam("Cannot delete root Assets or Packages folder",
                    "Target a specific asset or subfolder instead of the project root.");

            return null;
        }

        /// <summary>
        /// Validates both the safety and existence of an asset path.
        /// Usage: if (Validate.SafePathExists(path, "path") is object err) return err;
        /// </summary>
        public static object SafePathExists(string path, string paramName)
        {
            var safeErr = SafePath(path, paramName);
            if (safeErr != null) return safeErr;
            if (!SkillsCommon.PathExists(path))
                return new
                {
                    error = $"Path does not exist: {path}",
                    errorCode = SkillErrorCode.TargetNotFound.ToWireString(),
                    retryStrategy = SkillErrorResponse.RetryFindAndRetry,
                    relatedSkills = new[] { "asset:find", "asset:get_info" },
                    suggestedFixes = new[]
                    {
                        new
                        {
                            action = "find_target",
                            skill = "asset",
                            args = new { action = "find" },
                            reason = "Resolve the real project path first — asset paths are case-sensitive and must start with Assets/ or Packages/."
                        }
                    }
                };
            return null;
        }

        /// <summary>
        /// Ensures the parent directory of a file path exists.
        /// </summary>
        public static void EnsureDirectoryExists(string filePath)
        {
            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
        }
    }

}

// Producer:Betsy
