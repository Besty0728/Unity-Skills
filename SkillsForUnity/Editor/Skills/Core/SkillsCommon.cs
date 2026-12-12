using UnityEngine;
using UnityEditor;
using UnityEditorInternal;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using UnityEngine.SceneManagement;
using Newtonsoft.Json;

namespace UnitySkills
{
    /// <summary>
    /// Utility methods shared across skill modules.
    /// </summary>
    public static class SkillsCommon
    {
        /// <summary>UTF-8 encoding without a BOM.</summary>
        public static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        /// <summary>Shared JSON settings: Unicode is emitted directly and readably, without escaping.</summary>
        public static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            StringEscapeHandling = Newtonsoft.Json.StringEscapeHandling.Default
        };

        /// <summary>
        /// Same as <see cref="JsonSettings"/>, but null members are dropped rather than written as <c>null</c>.
        /// Reserved for <c>?wire=v2</c> manifest payloads, where "field absent" means "default / not applicable".
        /// All other responses must keep emitting explicit nulls — never redirect an existing path to this instance.
        /// </summary>
        public static readonly JsonSerializerSettings JsonSettingsOmitNull = new JsonSerializerSettings
        {
            StringEscapeHandling = Newtonsoft.Json.StringEscapeHandling.Default,
            NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore
        };

        /// <summary>
        /// <c>JObject.Parse</c> that leaves every JSON string a string. The default reader turns an ISO-8601 string into a Date
        /// token, and reading that token back as a string (<c>ToObject</c>, <c>ToString</c>) yields culture-formatted text
        /// ("2026-11-06T06:07:50Z" becomes "11/06/2026 06:07:50"). Use it for any JSON that carries caller-supplied values.
        /// </summary>
        internal static Newtonsoft.Json.Linq.JObject ParseObjectKeepingStrings(string json)
        {
            using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None })
            {
                var parsed = Newtonsoft.Json.Linq.JObject.Load(reader);
                while (reader.Read())
                {
                    if (reader.TokenType != JsonToken.Comment)
                        throw new JsonReaderException("Additional text found in JSON string after parsing content.");
                }
                return parsed;
            }
        }

        /// <summary>
        /// Gets all loaded types across every non-dynamic assembly.
        /// </summary>
        public static System.Collections.Generic.IEnumerable<System.Type> GetAllLoadedTypes()
        {
            return System.AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => !a.IsDynamic)
                .SelectMany(a => { try { return a.GetTypes(); } catch { return System.Type.EmptyTypes; } });
        }

        /// <summary>
        /// Counts a mesh's triangles without allocating the full triangles array.
        /// </summary>
        public static int GetTriangleCount(UnityEngine.Mesh mesh)
        {
            int count = 0;
            for (int i = 0; i < mesh.subMeshCount; i++)
                count += (int)mesh.GetIndexCount(i);
            return count / 3;
        }

        /// <summary>Returns true if the path exists (file or directory).</summary>
        public static bool PathExists(string path) =>
            !string.IsNullOrEmpty(path) && (File.Exists(path) || Directory.Exists(path));

        /// <summary>Case-insensitive Levenshtein distance, for "did you mean" suggestions.</summary>
        internal static int EditDistance(string left, string right)
        {
            left = (left ?? string.Empty).ToLowerInvariant();
            right = (right ?? string.Empty).ToLowerInvariant();
            if (left.Length == 0) return right.Length;
            if (right.Length == 0) return left.Length;

            var previous = new int[right.Length + 1];
            var current = new int[right.Length + 1];
            for (int j = 0; j <= right.Length; j++)
                previous[j] = j;

            for (int i = 1; i <= left.Length; i++)
            {
                current[0] = i;
                for (int j = 1; j <= right.Length; j++)
                {
                    int cost = left[i - 1] == right[j - 1] ? 0 : 1;
                    current[j] = System.Math.Min(System.Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
                }
                var swap = previous;
                previous = current;
                current = swap;
            }

            return previous[right.Length];
        }

        /// <summary>All layer names currently defined in the Tags &amp; Layers window (built-in + user-defined).</summary>
        public static string[] DefinedLayerNames()
        {
            var names = new List<string>();
            for (int i = 0; i < 32; i++)
            {
                var n = LayerMask.LayerToName(i);
                if (!string.IsNullOrEmpty(n)) names.Add(n);
            }
            return names.ToArray();
        }

        /// <summary>
        /// Determines whether <paramref name="tag"/> is already registered in TagManager. An unregistered
        /// tag makes both GameObject.tag's setter and GameObject.FindGameObjectsWithTag fail -- the former
        /// silently (no throw, no effect), the latter by throwing UnityException -- so any tag write
        /// or tag-filtered read must pass this check first, rather than discovering the problem on impact.
        /// </summary>
        public static bool IsTagDefined(string tag)
        {
            if (string.IsNullOrEmpty(tag))
                return false;
            return InternalEditorUtility.tags.Contains(tag);
        }

        /// <summary>
        /// Case-insensitive Levenshtein nearest match, for a "did you mean" suggestion: null when
        /// nothing is close enough. The threshold scales with the input's length (at least 2, else
        /// a third of it) -- the same bound <c>BatchExecutor.SuggestField</c> used before this was
        /// extracted for reuse by other "unknown value, did you mean" error paths.
        /// </summary>
        public static string ClosestMatch(string input, IEnumerable<string> candidates)
        {
            string best = null;
            int bestDistance = int.MaxValue;
            foreach (var candidate in candidates)
            {
                int distance = EditDistance(input, candidate);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }
            return best != null && bestDistance <= System.Math.Max(2, (input?.Length ?? 0) / 3) ? best : null;
        }

        // -----------------------------------------------------------------
        // Unified type lookup (cached, shared by every ReflectionHelper)
        // -----------------------------------------------------------------

        private static readonly Dictionary<string, System.Type> _findTypeCache =
            new Dictionary<string, System.Type>();

        /// <summary>
        /// Looks up a type by fully-qualified name across all loaded assemblies.
        /// The result is cached (including a null miss), so subsequent lookups are O(1).
        /// </summary>
        public static System.Type FindTypeByName(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return null;
            if (_findTypeCache.TryGetValue(fullName, out var cached)) return cached;

            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var t = asm.GetType(fullName, throwOnError: false);
                    if (t != null) { _findTypeCache[fullName] = t; return t; }
                }
                catch { /* skip assemblies that fail to enumerate */ }
            }

            _findTypeCache[fullName] = null;
            return null;
        }
    }
}

// Producer:Betsy
