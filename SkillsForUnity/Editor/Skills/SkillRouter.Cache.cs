using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnitySkills.Internal;
using UnityEngine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    public static partial class SkillRouter
    {
        /// <summary>
        /// HTTP thread fast lane: GET /skills, GET /skills/schema (including query variants), and GET /skills/meta
        /// return the cached json + ETag (first 16 hex of SHA256) directly once the string cache has been built by the main thread, bypassing the main-thread queue.
        /// A miss (cache not yet built / path doesn't belong to these three endpoints) returns false.
        /// /skills/recommend, /skills/chain, /skills/batch, and other paths that don't match exactly always go through the slow path.
        /// Routing is delegated entirely to <see cref="ResolveGetSurface"/> -- the same logic as the main thread's BuildFilteredOutput,
        /// so bare /skills lands on the brief cache string on both paths, never brief on one and full on the other.
        /// Likewise, an invalid ?category=/?operation= value must also fall back to the slow path here: consistent routing alone isn't enough, the two paths'
        /// judgment of "should this query be rejected" must agree too.
        /// </summary>
        internal static bool TryGetCachedGetResponse(string path, string query, out string json, out string etag)
        {
            json = null;
            etag = null;

            string manifestType = ResolveManifestTypeForPath(path);
            if (manifestType == null)
                return false;

            var rawFilters = ParseQueryString(query);
            if (FindSkillSelectorLikeKey(rawFilters) != null)
                return false;
            var filters = StripUnrecognizedFilterKeys(rawFilters);

            // Same determination as the main thread (FindInvalidNarrowingFilterKey, pure string comparison, no Unity API touched):
            // an invalid ?category=/?operation= value always falls back to the slow path to mint the error body. Without this step, the Brief/Meta
            // surfaces would bypass validation entirely -- they don't consult _filteredOutputCache, they return _cachedBrief/_cachedMeta
            // (already built by the main thread) directly, so ?brief=1&category=Bogus would get a 200 catalog when the cache is warm,
            // and an error when it's cold -- two different answers for the same URL.
            if (FindInvalidNarrowingFilterKey(filters) != null)
                return false;

            // Calls ResolveGetSurface directly rather than through BuildGetCacheKey: the routing logic is still the same one, but filters
            // have already been parsed above, and going through BuildGetCacheKey again would parse the query a second time for nothing on every fast-path request.
            string cacheKey = ResolveGetSurface(manifestType, filters, rawFilters, out var surface);
            switch (surface)
            {
                case GetSurface.Meta:
                    json = ResolveWireVersion(filters) == WireV2 ? _cachedMetaV2 : _cachedMeta;
                    break;
                case GetSurface.Brief:
                    json = _cachedBrief;
                    break;
                case GetSurface.FullV1:
                    json = manifestType == "schema" ? _cachedSchema : _cachedManifest;
                    break;
                default:
                    _filteredOutputCache.TryGetValue(cacheKey, out json);
                    break;
            }

            if (json == null)
                return false;

            etag = GetOrComputeEtag(cacheKey, json);
            return true;
        }

        /// <summary>
        /// Main-thread slow path only: gets the ETag for output just built for /skills, /skills/schema, or /skills/meta. Shares
        /// <see cref="BuildGetCacheKey"/> and
        /// <see cref="GetOrComputeEtag"/> with <see cref="TryGetCachedGetResponse"/>, so the same content gets an identical etag
        /// whether it comes from the slow path or the HTTP thread's fast path -- otherwise the client would flip-flop between the two paths, and If-None-Match would never hit a 304.
        /// Returns null when json is empty (an error response, etc.); the caller should not send an ETag header in that case.
        /// </summary>
        internal static string GetEtagForCachedGet(string path, string query, string json)
        {
            if (string.IsNullOrEmpty(json))
                return null;
            return GetOrComputeEtag(BuildGetCacheKey(path, query, out _), json);
        }

        /// <summary>
        /// Manifest-family paths -> manifestType; every other path returns null. Pure string matching, safe to call on the HTTP thread.
        /// </summary>
        private static string ResolveManifestTypeForPath(string path)
        {
            if (string.Equals(path, "/skills", StringComparison.OrdinalIgnoreCase)) return "manifest";
            if (string.Equals(path, "/skills/schema", StringComparison.OrdinalIgnoreCase)) return "schema";
            if (string.Equals(path, MetaEndpointPath, StringComparison.OrdinalIgnoreCase)) return "meta";
            return null;
        }

        /// <summary>
        /// Stays consistent with BuildFilteredOutput's routing: the same <see cref="ResolveGetSurface"/> decides
        /// the surface and the cache key (an unknown path is treated as manifest, reachable only through
        /// <see cref="GetEtagForCachedGet"/>'s defensive fallback).
        /// </summary>
        private static string BuildGetCacheKey(string path, string query, out GetSurface surface)
        {
            string manifestType = ResolveManifestTypeForPath(path) ?? "manifest";
            var rawFilters = ParseQueryString(query);
            var filters = StripUnrecognizedFilterKeys(rawFilters);
            return ResolveGetSurface(manifestType, filters, rawFilters, out surface);
        }

        /// <summary>
        /// Gets an ETag memoized by (cache key, json reference): only reused when the entry exists and its Json reference
        /// matches the current cached string, otherwise recomputed and overwritten -- ensuring that after Refresh() rebuilds the cache, a stale etag never falsely triggers a 304.
        /// </summary>
        private static string GetOrComputeEtag(string cacheKey, string json)
        {
            if (_etagCache.TryGetValue(cacheKey, out var entry) && ReferenceEquals(entry.Json, json))
                return entry.Etag;

            string etag = ComputeEtag(json);
            if (_etagCache.Count >= MaxCacheEntries) _etagCache.Clear();
            _etagCache[cacheKey] = (json, etag);
            return etag;
        }

        private static string ComputeEtag(string json)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(json));
                var sb = new System.Text.StringBuilder(16);
                for (int i = 0; i < 8; i++)
                    sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

    }
}

// Producer:Betsy
