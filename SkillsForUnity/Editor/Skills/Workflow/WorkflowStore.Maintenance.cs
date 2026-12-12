using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills
{
    internal static partial class WorkflowStore
    {
        #region Seal, eviction, GC, clear

        /// <summary>
        /// Seals the active segment once it reached its cap: renames it to log.&lt;n&gt;.jsonl, writes its .refs and the
        /// head. A failed rename (a Windows reader) leaves it growing until the next pass; <paramref name="unreadable"/> is
        /// set when the segment could not be read for its references.
        /// </summary>
        internal static bool SealIfNeeded(long knownNextSeq, out bool unreadable)
        {
            unreadable = false;
            EnsureInitialized();
            if (!NeedsSeal || !_headReadable || !File.Exists(ActiveLogPath))
                return false;

            var refs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long maxSeq = 0;
            if (!TryScanRefs(ActiveLogPath, refs, ref maxSeq))
            {
                unreadable = true;
                return false;
            }

            int n = _head.LastSegment + 1;
            while (File.Exists(SegmentPath(n)) || File.Exists(RefsPath(n)))
                n++;
            try
            {
                File.Move(ActiveLogPath, SegmentPath(n));
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"Workflow history segment could not be sealed yet: {ex.Message}");
                return false;
            }

            _activeBytes = 0;
            _activeLines = 0;
            _head.LastSegment = n;
            _head.NextSeq = Math.Max(Math.Max(_head.NextSeq, maxSeq + 1), Math.Max(knownNextSeq, _nextSeqWithoutReplay));
            // A crash before the .refs lands is repaired on load, which rebuilds a missing list from its segment.
            TryWriteRefs(n, refs);
            TryWriteHead();
            return true;
        }

        internal sealed class EvictionResult
        {
            internal bool Unreadable;
            internal bool NeedsGc;
            internal int RemovedSegments;
            internal long RemovedSegmentBytes;
        }

        /// <summary>
        /// Deletes whole sealed segments, oldest first, while the oldest one's newest record (its write time) is older than
        /// <paramref name="maxAgeDays"/> or the log plus the blobs would still exceed <paramref name="capacityBytes"/> after
        /// the GC that follows. The active segment is never evicted. A blob is freed by deleting segments up to the last one
        /// naming it, unless <paramref name="liveHashes"/> or the 10-minute write grace keeps it. 0 disables a limit.
        /// </summary>
        internal static EvictionResult EvictSegments(long capacityBytes, int maxAgeDays, HashSet<string> liveHashes, bool force)
        {
            EnsureInitialized();
            _bytesSinceSizeCheck = 0;
            WorkflowFileStore.TakeNewBlobBytes();
            var result = new EvictionResult();

            var segments = ListSealedSegments();
            var segmentRefs = new List<HashSet<string>>(segments.Count);
            var segmentBytes = new List<long>(segments.Count);
            var segmentTimes = new List<DateTime>(segments.Count);
            foreach (int n in segments)
            {
                var refs = ReadOrRebuildRefs(n);
                if (refs == null)
                {
                    result.Unreadable = true;
                    return result;
                }
                segmentRefs.Add(refs);
                segmentBytes.Add(FileLength(SegmentPath(n)) + FileLength(RefsPath(n)));
                segmentTimes.Add(File.GetLastWriteTimeUtc(SegmentPath(n)));
            }

            var activeRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long ignored = 0;
            if (File.Exists(ActiveLogPath) && !TryScanRefs(ActiveLogPath, activeRefs, ref ignored))
            {
                result.Unreadable = true;
                return result;
            }

            var lastRef = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < segmentRefs.Count; i++)
                foreach (string hash in segmentRefs[i])
                    lastRef[hash] = i;
            foreach (string hash in activeRefs)
                lastRef[hash] = int.MaxValue;
            if (liveHashes != null)
                foreach (string hash in liveHashes)
                    lastRef[hash] = int.MaxValue;

            long logBytes = segmentBytes.Sum() + FileLength(ActiveLogPath) + FileLength(HeadPath);
            long blobBytes = 0;
            long orphanBytes = 0;
            var freedWithSegment = new long[segments.Count];
            DateTime graceCutoff = DateTime.UtcNow - WorkflowFileStore.RecentWriteGrace;
            foreach (var entry in WorkflowFileStore.ListEntries())
            {
                blobBytes += entry.bytes;
                if (entry.lastWrite > graceCutoff)
                    continue;
                if (!lastRef.TryGetValue(entry.hash, out int last))
                    orphanBytes += entry.bytes;
                else if (last < segments.Count)
                    freedWithSegment[last] += entry.bytes;
            }

            int evict = 0;
            if (maxAgeDays > 0)
            {
                DateTime ageCutoff = DateTime.UtcNow.AddDays(-maxAgeDays);
                while (evict < segments.Count && segmentTimes[evict] < ageCutoff)
                    evict++;
            }
            bool overCapacity = capacityBytes > 0 && logBytes + blobBytes > capacityBytes;
            if (overCapacity)
            {
                long remaining = logBytes + blobBytes - orphanBytes;
                for (int i = 0; i < evict; i++)
                    remaining -= segmentBytes[i] + freedWithSegment[i];
                while (evict < segments.Count && remaining > capacityBytes)
                {
                    remaining -= segmentBytes[evict] + freedWithSegment[evict];
                    evict++;
                }
            }

            for (int i = 0; i < evict; i++)
            {
                try
                {
                    File.Delete(SegmentPath(segments[i]));
                }
                catch (Exception ex)
                {
                    SkillsLogger.LogWarning($"Failed to delete workflow history segment {segments[i]}: {ex.Message}");
                    break;
                }
                try { File.Delete(RefsPath(segments[i])); }
                catch (Exception) { /* An orphan .refs names no segment and is removed by the next clear. */ }
                result.RemovedSegments++;
                result.RemovedSegmentBytes += segmentBytes[i];
            }

            result.NeedsGc = force || overCapacity || result.RemovedSegments > 0;
            if (result.RemovedSegments > 0)
                SkillsLogger.LogWorkflow($"Workflow cleanup removed {result.RemovedSegments} history segment(s)");
            return result;
        }

        /// <summary>
        /// Deletes every blob no segment names, unless <paramref name="liveHashes"/> or the 10-minute write grace keeps it.
        /// False (nothing deleted) when a segment could not be read.
        /// </summary>
        internal static bool CollectGarbage(HashSet<string> liveHashes, out int removedCount, out long removedBytes)
        {
            removedCount = 0;
            removedBytes = 0;
            EnsureInitialized();

            var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (int n in ListSealedSegments())
            {
                var refs = ReadOrRebuildRefs(n);
                if (refs == null)
                    return false;
                referenced.UnionWith(refs);
            }
            long ignored = 0;
            if (File.Exists(ActiveLogPath) && !TryScanRefs(ActiveLogPath, referenced, ref ignored))
                return false;
            if (liveHashes != null)
                referenced.UnionWith(liveHashes);

            WorkflowFileStore.CollectGarbage(referenced, out removedCount, out removedBytes);
            return true;
        }

        /// <summary>
        /// Deletes the whole log and every blob except <paramref name="keepHashes"/> (the open task's), whatever their age;
        /// seqs keep counting from <paramref name="nextSeq"/>.
        /// </summary>
        internal static void Clear(long nextSeq, HashSet<string> keepHashes)
        {
            EnsureInitialized();
            if (Directory.Exists(Root))
            {
                DirectoryEnumerationsForTests++;
                foreach (string path in Directory.GetFiles(Root, "log.*"))
                {
                    try { File.Delete(path); }
                    catch (Exception ex) { SkillsLogger.LogError($"Failed to delete {Path.GetFileName(path)} while clearing workflow history: {ex.Message}"); }
                }
            }
            WorkflowFileStore.CollectGarbage(keepHashes ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                out _, out _, includeRecentWrites: true);

            _head.NextSeq = nextSeq;
            TryWriteHead();
            _activeBytes = 0;
            _activeLines = 0;
            _nextSeqWithoutReplay = 0;
            _bytesSinceSizeCheck = 0;
        }

        /// <summary>Bytes of the log: every segment, its .refs and the head.</summary>
        internal static long GetLogBytes()
        {
            if (!Directory.Exists(Root))
                return 0;

            long total = 0;
            DirectoryEnumerationsForTests++;
            foreach (string path in Directory.EnumerateFiles(Root))
            {
                string name = Path.GetFileName(path);
                if (name == HeadName || name.StartsWith("log.", StringComparison.Ordinal))
                    total += FileLength(path);
            }
            return total;
        }

        private static long FileLength(string path)
        {
            try { return File.Exists(path) ? new FileInfo(path).Length : 0; }
            catch (Exception) { return 0; }
        }

        #endregion

        /// <summary>Points the store at <paramref name="root"/> (null = the project's) with fresh state and default caps.</summary>
        internal static void SetRootOverrideForTests(string root)
        {
            _rootOverride = string.IsNullOrEmpty(root) ? null : Path.GetFullPath(root);
            SegmentMaxBytesForTests = 0;
            SegmentMaxLinesForTests = 0;
            SegmentReadFailsForTests = null;
            AppendFailsForTests = false;
            ResetState();
        }

        /// <summary>Forgets everything read from disk, as a domain reload does.</summary>
        internal static void ResetState()
        {
            _initialized = false;
            _head = new Head();
            _headReadable = false;
            _activeBytes = 0;
            _activeLines = -1;
            _nextSeqWithoutReplay = 0;
            _bytesSinceSizeCheck = 0;
            LastReplaySkippedLines = 0;
        }
    }
}

// Producer:Betsy
