using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnitySkills.Internal;
using Object = UnityEngine.Object;

namespace UnitySkills
{
    public static class RenderDebugSkills
    {
        private static readonly Lazy<FrameDebuggerApi> Api = new Lazy<FrameDebuggerApi>(FrameDebuggerApi.Find);
        private static readonly HashSet<string> DrawKinds = new HashSet<string>(StringComparer.Ordinal)
        {
            "StaticBatch", "DynamicBatch", "Mesh", "DynamicGeometry", "GLDraw", "InstancedMesh",
            "SRPBatch", "HybridBatch", "DrawMesh", "DrawInstanced", "DrawDynamic"
        };

        [UnitySkill("render_debug", "Inspect the rendered frame with Unity Frame Debugger and report render passes, draw calls and batch break causes.",
            Category = SkillCategory.Profiler, Operation = SkillOperation.Analyze,
            Tags = new[] { "draw call", "batch break", "shader", "frame debugger", "render pass", "SRP" })]
        [SkillAction("inspect_frame", "Capture one local Frame Debugger frame. Aggregate draw events by pass, shader and material, and report native batching break reasons. Poll the returned job.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, LongRunning = true,
            Params = new[] { "maxEvents" },
            Outputs = new[] { "status", "jobId", "kind", "waitUrl" })]
        public static object RenderDebug(string action,
            [SkillParam("Maximum draw events to inspect in detail. Totals include every event in the captured frame.")]
            int maxEvents = 256)
        {
            if (!string.Equals(action, "inspect_frame", StringComparison.OrdinalIgnoreCase))
                return SkillParamUtil.InvalidValueError(action, "action", new[] { "inspect_frame" });
            if (Validate.InRange(maxEvents, 1, 1000, "maxEvents") is object limitError) return limitError;
            var api = Api.Value;
            if (api == null)
                return Error("Unity's Frame Debugger API is unavailable in this editor version.");
            if (!(bool)api.Supported.GetValue(null))
                return Error("The local Frame Debugger needs a supported graphics device and multithreaded rendering.");
            if (FrameDebugger.enabled)
                return Error("The Frame Debugger is already in use. Close its capture before requesting another.");
            var view = Resources.FindObjectsOfTypeAll(api.GameView).OfType<EditorWindow>().FirstOrDefault();
            if (view == null)
                return Error("Open a Game View before capturing a frame.");

            var session = new Capture(api, view, maxEvents);
            try
            {
                session.Enable();
                var job = AsyncJobService.StartTransientJob("render_frame", "Capturing Frame Debugger render events.", session.Tick, session.Dispose);
                return new { success = true, status = "accepted", jobId = job.jobId, kind = job.kind, waitUrl = AsyncJobService.BuildWaitUrl(job.jobId) };
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }

        private sealed class FrameDebuggerApi
        {
            internal PropertyInfo Supported, Limit;
            internal MethodInfo Enable, Events, Detail, EventName, EventObject, Causes, MarkForRepaint;
            internal Type GameView, Data;
            internal FieldInfo Type, Object, Index, Shader, Pass, DrawCalls, BatchBreak, Material, ComponentId, RenderTarget;

            internal static FrameDebuggerApi Find()
            {
                var utility = AppDomain.CurrentDomain.GetAssemblies().Select(assembly =>
                    assembly.GetType("UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerUtility") ??
                    assembly.GetType("UnityEditorInternal.FrameDebuggerUtility") ??
                    assembly.GetType("UnityEditor.FrameDebuggerUtility")).FirstOrDefault(type => type != null);
                if (utility == null) return null;

                const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                var events = utility.GetMethod("GetFrameEvents", Flags);
                var eventType = events?.ReturnType.GetElementType();
                var detail = utility.GetMethod("GetFrameEventData", Flags);
                var data = detail?.GetParameters().Last().ParameterType;
                var api = new FrameDebuggerApi
                {
                    GameView = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"),
                    Data = data,
                    Supported = utility.GetProperty("locallySupported", Flags),
                    Limit = utility.GetProperty("limit", Flags),
                    Enable = utility.GetMethod("SetEnabled", Flags, null, new[] { typeof(bool), typeof(int) }, null),
                    Events = events,
                    Detail = detail,
                    EventName = utility.GetMethod("GetFrameEventInfoName", Flags),
                    EventObject = utility.GetMethod("GetFrameEventObject", Flags),
                    Causes = utility.GetMethod("GetBatchBreakCauseStrings", Flags),
                    MarkForRepaint = typeof(EditorApplication).GetMethod("SetSceneRepaintDirty", Flags),
                    Type = eventType?.GetField("m_Type"),
                    Object = eventType?.GetField("m_Obj"),
                    Index = data?.GetField("m_FrameEventIndex"),
                    Shader = data?.GetField("m_OriginalShaderName"),
                    Pass = data?.GetField("m_PassName"),
                    DrawCalls = data?.GetField("m_DrawCallCount"),
                    BatchBreak = data?.GetField("m_BatchBreakCause"),
                    Material = data?.GetField("m_MaterialName"),
                    ComponentId = data?.GetField("m_ComponentEntityId") ?? data?.GetField("m_ComponentInstanceID"),
                    RenderTarget = data?.GetField("m_RenderTargetName")
                };
                return api.GameView != null && api.Supported != null && api.Limit != null && api.Enable != null &&
                    api.Type != null && api.Index != null && api.Pass != null && api.Shader != null &&
                    api.DrawCalls != null && api.BatchBreak != null && api.Causes != null ? api : null;
            }
        }

        private sealed class Capture : IDisposable
        {
            private readonly FrameDebuggerApi _api;
            private readonly EditorWindow _view;
            private readonly int _maxEvents;
            private readonly bool _ownsPause = EditorApplication.isPlaying && !EditorApplication.isPaused;
            private readonly double _started = EditorApplication.timeSinceStartup;
            private readonly List<(int index, string kind, Object target)> _draws = new List<(int, string, Object)>();
            private readonly Dictionary<(string pass, string shader, string material), int> _groups =
                new Dictionary<(string, string, string), int>();
            private readonly Dictionary<string, BatchBreak> _breaks = new Dictionary<string, BatchBreak>(StringComparer.Ordinal);
            private readonly object _data;
            private string[] _causes;
            private int _totalEvents, _passes, _observedPasses, _subpasses, _index, _details, _extraCalls;
            private bool _enabled, _requested, _disposed;
            private double _requestedAt;
            private (string target, string pass) _previousPass;
            private IDisposable _backgroundScope;

            internal Capture(FrameDebuggerApi api, EditorWindow view, int maxEvents)
            {
                _api = api;
                _view = view;
                _maxEvents = maxEvents;
                _data = Activator.CreateInstance(api.Data, true);
            }

            internal void Enable()
            {
                _backgroundScope = EditorBackgroundKeepAlive.AcquireExecutionScope("render_debug");
                if (_ownsPause) EditorApplication.isPaused = true;
                _api.Enable.Invoke(null, new object[] { true, ProfilerWindowCapture.LocalEditorConnection });
                _enabled = true;
                _causes = _api.Causes.Invoke(null, null) as string[] ?? Array.Empty<string>();
                Repaint();
            }

            internal void Tick(BatchJobRecord job)
            {
                if (_disposed) return;
                double now = EditorApplication.timeSinceStartup;
                if (!FrameDebugger.enabled || _view == null)
                {
                    Dispose();
                    AsyncJobService.FailJob(job.jobId, "The Frame Debugger capture or Game View closed during inspection.");
                    return;
                }
                if (_totalEvents == 0)
                {
                    if (!CollectEvents())
                    {
                        if (now - _started > 8)
                        {
                            Dispose();
                            AsyncJobService.FailJob(job.jobId, "The Frame Debugger reported no render events. Render a scene in the Game View.");
                        }
                        else Repaint();
                        return;
                    }
                }
                int count = Math.Min(_maxEvents, _draws.Count);
                if (_index < count && now - _started <= 20)
                {
                    var draw = _draws[_index];
                    if (!_requested)
                    {
                        _api.Limit.SetValue(null, draw.index + 1);
                        _requested = true;
                        _requestedAt = now;
                        Repaint();
                        return;
                    }

                    _api.Index.SetValue(_data, -1);
                    if ((bool)_api.Detail.Invoke(null, new[] { (object)draw.index, _data }))
                        ReadDetail(draw.index, draw.kind, draw.target);
                    else if (now - _requestedAt < .5)
                    {
                        Repaint();
                        return;
                    }
                    _requested = false;
                    _index++;
                    job.status = "running";
                    job.currentStage = "reading_events";
                    job.progress = _index * 100 / count;
                    BatchPersistence.UpsertJob(job);
                    return;
                }

                if (_draws.Count > 0 && _details == 0)
                {
                    Dispose();
                    AsyncJobService.FailJob(job.jobId, "Unity exposed the frame event list but no draw event details.");
                    return;
                }
                var data = new Dictionary<string, object>
                {
                    ["eventCount"] = _totalEvents,
                    ["drawCalls"] = _draws.Count + _extraCalls,
                    ["drawCallCountIsLowerBound"] = _details < _draws.Count,
                    ["renderPasses"] = _passes > 0 ? _passes : _observedPasses,
                    ["renderPassCountSource"] = _passes > 0 ? "render_target_events" : "observed_draw_passes",
                    ["subpasses"] = _subpasses,
                    ["drawEvents"] = _draws.Count,
                    ["detailedDrawEvents"] = _details,
                    ["detailsTruncated"] = _details < _draws.Count,
                    ["topDrawCalls"] = _groups.OrderByDescending(group => group.Value).Take(15)
                        .Select(group => new { group.Key.pass, group.Key.shader, group.Key.material, drawCalls = group.Value }).ToArray(),
                    ["batchBreaks"] = _breaks.Values.OrderByDescending(item => item.count).Take(15)
                        .Select(item => new { batchBreakCause = item.reason, item.count, objects = item.objects.OrderBy(path => path).Take(32).ToArray() }).ToArray()
                };
                Dispose();
                AsyncJobService.CompleteJob(job.jobId, "Frame Debugger capture complete.", data);
            }

            private bool CollectEvents()
            {
                var events = _api.Events.Invoke(null, null) as Array;
                if (events == null || events.Length == 0) return false;
                _totalEvents = events.Length;
                for (int i = 0; i < events.Length; i++)
                {
                    var item = events.GetValue(i);
                    var kind = _api.Type.GetValue(item)?.ToString();
                    if (kind == "SetRenderTarget" || kind == "BeginRenderPass") _passes++;
                    if (kind == "BeginSubpass") _subpasses++;
                    if (kind != null && (DrawKinds.Contains(kind) || kind.StartsWith("Draw", StringComparison.Ordinal)))
                        _draws.Add((i, kind, _api.Object?.GetValue(item) as Object));
                }
                return true;
            }

            private void ReadDetail(int index, string kind, Object target)
            {
                int calls = Math.Max(1, (int)_api.DrawCalls.GetValue(_data));
                _extraCalls += calls - 1;
                _details++;
                string shader = _api.Shader.GetValue(_data) as string;
                string pass = _api.Pass.GetValue(_data) as string;
                if (string.IsNullOrEmpty(pass))
                    pass = _api.EventName?.Invoke(null, new object[] { index }) as string ?? kind;
                var passKey = (_api.RenderTarget?.GetValue(_data) as string, pass);
                if (_details == 1 || passKey != _previousPass) _observedPasses++;
                _previousPass = passKey;
                if (target == null)
                    target = _api.EventObject?.Invoke(null, new object[] { index }) as Object;
                if (target == null && _api.ComponentId?.GetValue(_data) is int componentId)
                    target = UnityObjectIdUtility.ObjectIdToObject(componentId);
                GameObject go = target as GameObject ?? (target as Component)?.gameObject;
                var renderer = target as Renderer ?? go?.GetComponent<Renderer>();
                string material = _api.Material?.GetValue(_data) as string;
                if (string.IsNullOrEmpty(material) && renderer != null)
                {
                    var matches = renderer.sharedMaterials.Where(m => m != null && m.shader != null && m.shader.name == shader).Distinct().ToArray();
                    if (matches.Length == 1) material = matches[0].name;
                }
                var key = (pass, shader, material);
                _groups.TryGetValue(key, out int previous);
                _groups[key] = previous + calls;

                int reason = (int)_api.BatchBreak.GetValue(_data);
                if (reason <= 0 || reason >= _causes.Length || string.IsNullOrWhiteSpace(_causes[reason])) return;
                string cause = _causes[reason];
                if (!_breaks.TryGetValue(cause, out var group))
                    _breaks[cause] = group = new BatchBreak { reason = cause };
                group.count++;
                if (go != null) group.objects.Add(GameObjectFinder.GetPath(go));
            }

            private void Repaint()
            {
                _api.MarkForRepaint?.Invoke(null, null);
                _view.Repaint();
                EditorBackgroundKeepAlive.PulseMainThread();
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                try
                {
                    if (_enabled)
                    {
                        _enabled = false;
                        _api.Enable.Invoke(null, new object[] { false, ProfilerWindowCapture.LocalEditorConnection });
                    }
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
                        if (_ownsPause && EditorApplication.isPlaying) EditorApplication.isPaused = false;
                        if (_view != null) _view.Repaint();
                    }
                }
            }
        }

        private sealed class BatchBreak
        {
            internal string reason;
            internal int count;
            internal readonly HashSet<string> objects = new HashSet<string>(StringComparer.Ordinal);
        }

        private static object Error(string message) => new { error = message, errorCode = SkillParamUtil.SemanticInvalidCode };
    }
}

// Producer:Betsy
