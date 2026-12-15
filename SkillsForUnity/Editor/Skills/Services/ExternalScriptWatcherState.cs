using System.Threading;
using System;
using System.IO;

namespace UnitySkills
{
    /// <summary>Atomic event journal shared by filesystem callbacks and the editor main thread.</summary>
    internal sealed class ExternalScriptWatcherState
    {
        private readonly string[] _paths;
        private readonly long[] _sequences;
        private long _sequence;
        private long _consumed;
        private long _lastDirtyUtcTicks;

        internal ExternalScriptWatcherState(int capacity)
        {
            _paths = new string[capacity];
            _sequences = new long[capacity];
        }

        internal long Sequence => Interlocked.Read(ref _sequence);
        internal long ConsumedSequence => Interlocked.Read(ref _consumed);
        internal long LastDirtyUtcTicks => Interlocked.Read(ref _lastDirtyUtcTicks);
        internal bool Pending => Sequence > ConsumedSequence;

        internal long Record(string path, long utcTicks)
        {
            long sequence = Interlocked.Increment(ref _sequence);
            int slot = (int)((sequence - 1) % _paths.Length);
            Interlocked.Exchange(ref _paths[slot], path);
            Interlocked.Exchange(ref _sequences[slot], sequence);
            Interlocked.Exchange(ref _lastDirtyUtcTicks, utcTicks);
            return sequence;
        }

        internal bool TryRead(long sequence, out string path)
        {
            int slot = (int)((sequence - 1) % _paths.Length);
            if (Interlocked.Read(ref _sequences[slot]) != sequence)
            {
                path = null;
                return false;
            }
            path = Interlocked.CompareExchange(ref _paths[slot], null, null);
            return true;
        }

        internal void ConsumeThrough(long sequence)
        {
            long current;
            while ((current = Interlocked.Read(ref _consumed)) < sequence)
                if (Interlocked.CompareExchange(ref _consumed, sequence, current) == current) break;
        }

        private static readonly char[] PathSeparators = { '/', '\\' };

        internal static bool IsScriptDomainPath(string path, string rootPath = null)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            string extension;
            try { extension = Path.GetExtension(path); }
            catch (Exception) { return false; }

            if (!string.Equals(extension, ".cs", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".asmdef", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".asmref", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".rsp", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string relativeScope = StripWatchRoot(path, rootPath);
            string[] segments = relativeScope.Split(PathSeparators, StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
                return false;

            string fileName = segments[segments.Length - 1];
            if (fileName.Length == 0 || fileName[0] == '.')
                return false;

            for (int i = 0; i < segments.Length - 1; i++)
            {
                if (IsIgnoredDirectorySegment(segments[i]))
                    return false;
            }

            return true;
        }

        private static string StripWatchRoot(string path, string rootPath)
        {
            if (string.IsNullOrWhiteSpace(rootPath) || path.Length <= rootPath.Length)
                return path;

            int rootLen = rootPath.Length;
            while (rootLen > 0 && (rootPath[rootLen - 1] == '/' || rootPath[rootLen - 1] == '\\'))
                rootLen--;

            if (rootLen == 0 || path.Length <= rootLen)
                return path;

            for (int i = 0; i < rootLen; i++)
            {
                char a = path[i];
                char b = rootPath[i];
                if ((a == '/' || a == '\\') && (b == '/' || b == '\\'))
                    continue;
                if (char.ToUpperInvariant(a) != char.ToUpperInvariant(b))
                    return path;
            }

            char boundary = path[rootLen];
            return boundary == '/' || boundary == '\\' ? path.Substring(rootLen + 1) : path;
        }

        private static bool IsIgnoredDirectorySegment(string segment)
        {
            if (string.IsNullOrEmpty(segment) || segment == "." || segment == "..")
                return false;
            if (segment[0] == '.')
                return true;
            if (segment[segment.Length - 1] == '~')
                return true;
            return string.Equals(segment, "obj", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(segment, "bin", StringComparison.OrdinalIgnoreCase);
        }
    }
}

// Producer:Betsy
