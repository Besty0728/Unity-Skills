using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine.Profiling;

namespace UnitySkills
{
    internal static class ProfilerWindowCapture
    {
        // Unity uses -1 for the in-process Editor connection, including when profiling Play Mode.
        internal const int LocalEditorConnection = -1;

        private static readonly string[] Names =
        {
            "Main Thread", "Render Thread", "GC Reserved Memory", "GC Alloc In Frame",
            "Draw Calls Count", "SetPass Calls Count", "Triangles Count"
        };

        private static Session _active;

        internal static object Start(int frames, string markerName)
        {
            if (Validate.InRange(frames, 1, 240, "frames") is object rangeError) return rangeError;
            if (markerName != null && Validate.Required(markerName, "markerName") is object markerError) return markerError;
            if (_active != null)
                return new { error = "A profiler window capture is already running.", errorCode = SkillParamUtil.SemanticInvalidCode };
            if (ProfilerDriver.connectedProfiler != LocalEditorConnection)
                return new { error = "Select the local Editor or Play Mode target in the Profiler before recording.", errorCode = SkillParamUtil.SemanticInvalidCode };
            var session = new Session(frames, markerName);
            try
            {
                session.Begin();
                _active = session;
                var job = AsyncJobService.StartTransientJob("profile_window", "Collecting profiler frames.", session.Tick, session.Dispose);
                return new { success = true, status = "accepted", jobId = job.jobId, kind = job.kind, waitUrl = AsyncJobService.BuildWaitUrl(job.jobId) };
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }

        private sealed class Session : IDisposable
        {
            private readonly int _frames;
            private readonly string _markerName;
            private readonly double _startedAt = EditorApplication.timeSinceStartup;
            private readonly bool _wasEnabled = ProfilerDriver.enabled;
            private readonly bool _wasEditor = ProfilerDriver.profileEditor;
            private readonly bool _hadCpu = ProfilerDriver.IsAreaEnabled(ProfilerArea.CPU);
            private readonly List<Counter> _counters = new List<Counter>();
            private IDisposable _backgroundScope;
            private int _firstIndex;
            private bool _disposed;

            internal Session(int frames, string markerName)
            {
                _frames = frames;
                _markerName = markerName;
            }

            internal void Begin()
            {
                _backgroundScope = EditorBackgroundKeepAlive.AcquireExecutionScope("profiler_capture");
                if (!_wasEnabled)
                {
                    ProfilerDriver.profileEditor = !EditorApplication.isPlaying;
                    ProfilerDriver.enabled = true;
                }
                if (!_hadCpu)
                    ProfilerDriver.SetAreaEnabled(ProfilerArea.CPU, true);

                var handles = new List<ProfilerRecorderHandle>();
                ProfilerRecorderHandle.GetAvailable(handles);
                var selected = new HashSet<string>(StringComparer.Ordinal);
                foreach (var handle in handles)
                {
                    var description = ProfilerRecorderHandle.GetDescription(handle);
                    string name = description.Name == "GC Allocated In Frame" ? "GC Alloc In Frame" : description.Name;
                    if (!Names.Contains(name) || !selected.Add(name))
                        continue;
                    var recorder = new ProfilerRecorder(handle, _frames,
                        ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately |
                        ProfilerRecorderOptions.SumAllSamplesInFrame | ProfilerRecorderOptions.WrapAroundWhenCapacityReached);
                    _counters.Add(new Counter(name, description.UnitType.ToString(), recorder));
                }
                _firstIndex = ProfilerDriver.lastFrameIndex + 1;
                EditorBackgroundKeepAlive.PulseMainThread();
            }

            internal void Tick(BatchJobRecord job)
            {
                if (_disposed)
                    return;
                if (!ProfilerDriver.enabled || ProfilerDriver.connectedProfiler != LocalEditorConnection)
                {
                    Dispose();
                    AsyncJobService.FailJob(job.jobId, "The local Profiler recording stopped during capture.");
                    return;
                }
                int last = ProfilerDriver.lastFrameIndex;
                int observed = last - _firstIndex + 1;
                if (observed < _frames)
                {
                    if (EditorApplication.timeSinceStartup - _startedAt > 45)
                    {
                        Dispose();
                        AsyncJobService.FailJob(job.jobId, "Timed out waiting for profiler frames. Check that the editor is rendering frames and the Profiler is connected locally.");
                        return;
                    }
                    int progress = Math.Max(0, observed) * 100 / _frames;
                    if (job.status != "running" || job.progress != progress)
                    {
                        job.status = "running";
                        job.currentStage = "recording";
                        job.progressStage = "recording";
                        job.progress = progress;
                        job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        BatchPersistence.UpsertJob(job);
                    }
                    EditorBackgroundKeepAlive.PulseMainThread();
                    return;
                }

                int first = Math.Max(last - _frames + 1, ProfilerDriver.firstFrameIndex);
                var durations = new List<(int index, float ms)>();
                var marker = _markerName == null ? null : new MarkerSummary(_markerName);
                for (int index = first; index <= last; index++)
                {
                    using (var view = Open(index))
                    {
                        if (!view.valid) continue;
                        durations.Add((index, view.frameTimeMs));
                        marker?.AddFrame(view);
                    }
                }
                if (durations.Count == 0)
                {
                    Dispose();
                    AsyncJobService.FailJob(job.jobId, "Unity did not expose main-thread hierarchy for the recorded frames.");
                    return;
                }
                double mean = durations.Average(item => item.ms);
                int slowest = durations.OrderByDescending(item => item.ms).First().index;
                int average = durations.OrderBy(item => Math.Abs(item.ms - mean)).First().index;
                var counters = _counters.Select(counter => counter.Summary()).ToArray();
                var result = new Dictionary<string, object>
                {
                    ["frameCount"] = _frames,
                    ["hierarchyFrameCount"] = durations.Count,
                    ["firstFrameIndex"] = first,
                    ["lastFrameIndex"] = last,
                    ["averageFrameMs"] = mean,
                    ["slowestFrame"] = Describe(slowest),
                    ["averageFrame"] = Describe(average),
                    ["counters"] = counters,
                    ["unavailableCounters"] = Names.Except(counters.Where(counter => counter.sampleCount != 0).Select(counter => counter.name)).ToArray()
                };
                if (marker != null) result["markerSummary"] = marker;
                Dispose();
                AsyncJobService.CompleteJob(job.jobId, "Profiler window captured.", result);
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                try
                {
                    foreach (var counter in _counters)
                        counter.Dispose();
                }
                finally
                {
                    try
                    {
                        var scope = _backgroundScope;
                        _backgroundScope = null;
                        scope?.Dispose();
                    }
                    finally
                    {
                        if (!_hadCpu)
                            ProfilerDriver.SetAreaEnabled(ProfilerArea.CPU, false);
                        if (!_wasEnabled)
                        {
                            ProfilerDriver.enabled = false;
                            ProfilerDriver.profileEditor = _wasEditor;
                        }
                        if (ReferenceEquals(_active, this)) _active = null;
                    }
                }
            }
        }

        private static HierarchyFrameDataView Open(int frame) =>
            ProfilerDriver.GetHierarchyFrameDataView(frame, 0, HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName,
                HierarchyFrameDataView.columnSelfTime, false);

        private static object Describe(int index)
        {
            using (var view = Open(index))
            {
                var timings = new Dictionary<string, Timing>(StringComparer.Ordinal);
                var allocations = new Dictionary<string, Allocation>(StringComparer.Ordinal);
                var work = new Stack<(int item, string parent)>();
                var children = new List<int>();
                work.Push((view.GetRootItemID(), null));
                while (work.Count > 0)
                {
                    var (item, parent) = work.Pop();
                    string name = view.GetItemName(item);
                    children.Clear();
                    view.GetItemChildren(item, children);
                    foreach (int child in children)
                        work.Push((child, name));
                    if (parent == null || string.IsNullOrEmpty(name))
                        continue;

                    double self = view.GetItemColumnDataAsDouble(item, HierarchyFrameDataView.columnSelfTime);
                    double total = view.GetItemColumnDataAsDouble(item, HierarchyFrameDataView.columnTotalTime);
                    int calls = (int)view.GetItemColumnDataAsDouble(item, HierarchyFrameDataView.columnCalls);
                    if (total > 0)
                    {
                        if (!timings.TryGetValue(name, out var timing))
                            timings[name] = timing = new Timing { name = name };
                        timing.selfMs += self;
                        timing.totalMs += total;
                        timing.calls += calls;
                    }

                    double bytes = view.GetItemColumnDataAsDouble(item, HierarchyFrameDataView.columnGcMemory);
                    foreach (int child in children)
                        bytes -= view.GetItemColumnDataAsDouble(child, HierarchyFrameDataView.columnGcMemory);
                    if (bytes <= 0) continue;
                    var source = name == "GC.Alloc" ? parent : name;
                    if (!allocations.TryGetValue(source, out var allocation))
                        allocations[source] = allocation = new Allocation { name = source };
                    allocation.gcAllocBytes += (long)bytes;
                    allocation.calls += calls;
                }

                return new
                {
                    frameIndex = index, thread = view.threadName, frameMs = view.frameTimeMs,
                    cpu = timings.Values.OrderByDescending(timing => timing.selfMs).Take(15).ToArray(),
                    gcAlloc = allocations.Values.OrderByDescending(allocation => allocation.gcAllocBytes).Take(15).ToArray()
                };
            }
        }

        private sealed class MarkerSummary
        {
            private readonly Stack<int> _items = new Stack<int>();
            private readonly List<int> _children = new List<int>();

            public readonly string name;
            public int observedFrames;
            public long totalGcAllocBytes, maxGcAllocBytes;

            internal MarkerSummary(string name) { this.name = name; }

            internal void AddFrame(HierarchyFrameDataView view)
            {
                int markerId = view.GetMarkerId(name);
                if (markerId == FrameDataView.invalidMarkerId) return;

                bool observed = false;
                long frameBytes = 0;
                PushChildren(view, view.GetRootItemID());
                while (_items.Count > 0)
                {
                    int item = _items.Pop();
                    if (view.GetItemMarkerID(item) == markerId)
                    {
                        // The inclusive column already counts nested allocations.
                        observed = true;
                        frameBytes += (long)view.GetItemColumnDataAsDouble(item, HierarchyFrameDataView.columnGcMemory);
                    }
                    else
                    {
                        PushChildren(view, item);
                    }
                }

                if (!observed) return;
                observedFrames++;
                totalGcAllocBytes += frameBytes;
                maxGcAllocBytes = Math.Max(maxGcAllocBytes, frameBytes);
            }

            private void PushChildren(HierarchyFrameDataView view, int item)
            {
                _children.Clear();
                view.GetItemChildren(item, _children);
                foreach (int child in _children)
                    _items.Push(child);
            }
        }

        private sealed class Timing
        {
            public string name;
            public double selfMs, totalMs;
            public int calls;
        }

        private sealed class Allocation
        {
            public string name;
            public long gcAllocBytes;
            public int calls;
        }

        private sealed class Counter : IDisposable
        {
            private readonly string _name, _unit;
            private ProfilerRecorder _recorder;
            internal Counter(string name, string unit, ProfilerRecorder recorder)
            {
                _name = name;
                _unit = unit;
                _recorder = recorder;
            }
            internal CounterSummary Summary()
            {
                var buffer = new List<ProfilerRecorderSample>();
                if (_recorder.Valid)
                    _recorder.CopyTo(buffer);
                var samples = buffer.Select(sample => sample.Value).ToArray();
                return new CounterSummary
                {
                    name = _name, unit = _unit, sampleCount = samples.Length, samples = samples,
                    min = samples.Length == 0 ? (long?)null : samples.Min(),
                    average = samples.Length == 0 ? (double?)null : samples.Average(),
                    max = samples.Length == 0 ? (long?)null : samples.Max()
                };
            }
            public void Dispose() => _recorder.Dispose();
        }

        private sealed class CounterSummary
        {
            public string name, unit;
            public int sampleCount;
            public long? min, max;
            public double? average;
            public long[] samples;
        }
    }
}

// Producer:Betsy
