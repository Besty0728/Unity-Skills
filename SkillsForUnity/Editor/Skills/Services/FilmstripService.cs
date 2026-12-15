using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;
using Object = UnityEngine.Object;

namespace UnitySkills
{
    internal static class FilmstripService
    {
        private const string JobKind = "visual_filmstrip";
        private const int Columns = 4;

        internal static Func<bool> BackgroundForTests;
        internal static Action<bool> SetBackgroundForTests;
        internal static Func<bool> PlayingForTests;
        internal static Func<bool> PausedForTests;
        internal static Func<int> FrameForTests;
        internal static Func<double> TimeForTests;
        internal static Func<Texture2D> ReadFrameForTests;
        internal static Action QueuePlayerLoopForTests;

        private static Session _activeSession;

        private static bool Background => BackgroundForTests?.Invoke() ?? Application.runInBackground;
        private static void SetBackground(bool value)
        {
            if (SetBackgroundForTests != null) SetBackgroundForTests(value);
            else Application.runInBackground = value;
        }
        private static bool IsPlaying => PlayingForTests?.Invoke() ?? EditorApplication.isPlaying;
        private static bool IsPaused => PausedForTests?.Invoke() ?? EditorApplication.isPaused;
        private static int CurrentFrame => FrameForTests?.Invoke() ?? Time.frameCount;
        private static double CurrentTime => TimeForTests?.Invoke() ?? EditorApplication.timeSinceStartup;
        private static Texture2D CaptureFrame() => ReadFrameForTests != null ? ReadFrameForTests() : VisualCaptureService.ReadGameViewFrame();
        private static void QueuePlayerLoop()
        {
            if (QueuePlayerLoopForTests != null) QueuePlayerLoopForTests();
            else EditorBackgroundKeepAlive.PulseMainThread();
        }

        internal static object Start(string savePath, string filename, int frameCount, int frameInterval,
            float[] timePoints, int maxDimension)
        {
            var seconds = timePoints;
            if (timePoints != null)
            {
                if (seconds.Length < 4 || seconds.Length > 8)
                    return VisualCaptureService.Invalid("timePoints", "Supply four to eight capture times.");
                for (int i = 0; i < seconds.Length; i++)
                    if (!(seconds[i] >= 0 && seconds[i] <= 120) || (i > 0 && seconds[i] <= seconds[i - 1]))
                        return VisualCaptureService.Invalid("timePoints", "Times must increase strictly and be between 0 and 120 seconds.");
                frameCount = seconds.Length;
            }
            else
            {
                if (Validate.InRange(frameCount, 4, 8, "frameCount") is object frameError) return frameError;
                if (Validate.InRange(frameInterval, 1, 600, "frameInterval") is object intervalError) return intervalError;
            }

            if (VisualCaptureService.GetOutputPath(savePath, filename, "filmstrip", out var path) is object pathError)
                return pathError;
            if (!IsPlaying || IsPaused)
                return VisualCaptureService.Invalid("action", "Filmstrip requires running, unpaused Play Mode.");
            if (VisualCaptureService.MinimizedWindowCaptureError("filmstrip") is object minimizedError)
                return minimizedError;
            if (ReadFrameForTests == null && !VisualCaptureService.HasGraphics)
                return VisualCaptureService.GraphicsUnavailable();

            if (_activeSession != null)
            {
                var existing = _activeSession.JobId != null ? AsyncJobService.Get(_activeSession.JobId) : null;
                if (existing != null && existing.status != "completed" && existing.status != "failed" && existing.status != "cancelled")
                    return VisualCaptureService.Invalid("action", "Another filmstrip capture is active; wait or cancel it before starting another.");
                _activeSession.Dispose();
            }

            var session = new Session(path, frameCount, frameInterval, seconds, maxDimension);
            try
            {
                session.Begin();
                var job = AsyncJobService.StartTransientJob(JobKind, "Capturing a Game View filmstrip.", session.Tick, session.Dispose);
                session.BindJob(job.jobId);
                return new { success = true, status = "accepted", jobId = job.jobId, kind = job.kind, waitUrl = AsyncJobService.BuildWaitUrl(job.jobId) };
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }

        internal static object Compose(string path, JObject[] frames)
        {
            if (frames.Length < 4 || frames.Length > 8)
                return VisualCaptureService.Invalid("filmstripPath", "A filmstrip needs four to eight captures.");
            if (VisualCaptureService.GetOutputPath(path, null, "filmstrip", out var destination) is object outputError)
                return outputError;

            var sheet = new Sheet(frames.Length, 1280);
            foreach (var frame in frames)
            {
                if (VisualCaptureService.ResolveInput(frame?.Value<string>("path"), "capture_frame", out var file) is object sourceError)
                    return sourceError;
                if (Path.GetFullPath(destination) == Path.GetFullPath(file))
                    return VisualCaptureService.Invalid("filmstripPath", "Use a separate PNG for the filmstrip.");
                if (VisualCaptureService.LoadPng(file, "capture_frame", out var texture) is object imageError)
                    return imageError;
                try { sheet.Append(texture, frame.Value<int>("frame"), frame.Value<double>("elapsedSeconds")); }
                finally { Object.DestroyImmediate(texture); }
            }
            return sheet.Write(destination);
        }

        private sealed class Session : IDisposable
        {
            private readonly string _path;
            private readonly int _count;
            private readonly int _interval;
            private readonly float[] _seconds;
            private readonly double _start;
            private readonly int _firstFrame;
            private readonly Sheet _sheet;
            private int _lastFrame = -1;
            private IDisposable _backgroundScope;
            private bool _originalRunInBackground;
            private bool _legacyBackgroundGuarded;
            private bool _disposed;

            internal string JobId { get; private set; }

            internal Session(string path, int count, int interval, float[] seconds, int maxDimension)
            {
                _path = path;
                _count = count;
                _interval = interval;
                _seconds = seconds;
                _start = CurrentTime;
                _firstFrame = CurrentFrame;
                _sheet = new Sheet(count, maxDimension);
            }

            internal void Begin()
            {
                // Keep Unity's PlayerLoop advancing even when the Editor window is unfocused.
                if (BackgroundForTests != null || SetBackgroundForTests != null)
                {
                    _originalRunInBackground = Background;
                    _legacyBackgroundGuarded = true;
                    SetBackground(true);
                }
                else
                {
                    _backgroundScope = EditorBackgroundKeepAlive.AcquireExecutionScope("filmstrip");
                }
                _activeSession = this;
                QueuePlayerLoop();
            }

            internal void BindJob(string jobId) => JobId = jobId;

            internal void Tick(BatchJobRecord job)
            {
                if (_disposed)
                    return;
                var minimizedError = VisualCaptureService.MinimizedWindowCaptureError("filmstrip") as JObject;
                if (minimizedError != null)
                {
                    Dispose();
                    AsyncJobService.FailJob(job.jobId, minimizedError.Value<string>("error"));
                    return;
                }
                if (!IsPlaying)
                {
                    Dispose();
                    AsyncJobService.FailJob(job.jobId, "Play Mode ended before the filmstrip was complete.");
                    return;
                }
                var elapsed = CurrentTime - _start;
                if (elapsed >= 150)
                {
                    Dispose();
                    AsyncJobService.FailJob(job.jobId, "Timed out waiting for the requested Game View frames.");
                    return;
                }

                if (_legacyBackgroundGuarded)
                    SetBackground(true);
                int currentFrame = CurrentFrame;
                if (IsPaused || currentFrame <= _lastFrame ||
                    (_seconds != null ? elapsed < _seconds[_sheet.Count] :
                        currentFrame - Math.Max(_lastFrame, _firstFrame) < (_sheet.Count == 0 ? 1 : _interval)))
                {
                    QueuePlayerLoop();
                    return;
                }

                Texture2D image = null;
                try
                {
                    image = CaptureFrame();
                    if (image == null)
                    {
                        Dispose();
                        AsyncJobService.FailJob(job.jobId, "Game View pixels are unavailable. Open the Game View during Play Mode.");
                        return;
                    }
                    _sheet.Append(image, currentFrame, elapsed);
                    _lastFrame = currentFrame;
                }
                catch
                {
                    Dispose();
                    throw;
                }
                finally
                {
                    if (image != null) Object.DestroyImmediate(image);
                }

                if (_sheet.Count == _count)
                {
                    try
                    {
                        var result = (Dictionary<string, object>)_sheet.Write(_path);
                        Dispose();
                        AsyncJobService.CompleteJob(job.jobId, "Filmstrip saved.", result);
                    }
                    catch
                    {
                        Dispose();
                        throw;
                    }
                }
                else
                {
                    job.status = "running";
                    job.currentStage = "capturing";
                    job.progressStage = "capturing";
                    job.progress = _sheet.Count * 100 / _count;
                    job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    BatchPersistence.UpsertJob(job);
                    QueuePlayerLoop();
                }
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                try
                {
                    if (_legacyBackgroundGuarded)
                    {
                        _legacyBackgroundGuarded = false;
                        SetBackground(_originalRunInBackground);
                    }
                    var scope = _backgroundScope;
                    _backgroundScope = null;
                    scope?.Dispose();
                }
                finally
                {
                    if (ReferenceEquals(_activeSession, this))
                        _activeSession = null;
                }
            }
        }

        private sealed class Sheet
        {
            private readonly int _count, _maxDimension;
            private readonly List<object> _frames = new List<object>();
            private CapturePixels _pixels;
            private Vector2Int _tile;

            internal Sheet(int count, int maxDimension)
            {
                _count = count;
                _maxDimension = maxDimension;
            }

            internal int Count => _frames.Count;

            internal void Append(Texture2D image, int frame, double seconds)
            {
                if (_pixels == null)
                {
                    int rows = (_count + Columns - 1) / Columns;
                    _tile = VisualCaptureService.PanelSize(image.width, image.height, Columns, rows, _maxDimension);
                    _pixels = new CapturePixels(_tile.x * Columns, _tile.y * rows);
                }

                var rect = VisualCaptureService.TileRect(_frames.Count, Columns, _tile);
                _pixels.Blit(CapturePixels.FromTexture(image).Letterbox(_tile.x, _tile.y), rect);
                _pixels.Label(seconds.ToString("0.00", CultureInfo.InvariantCulture) + "s", rect.x + 4, rect.y + 4, rect);
                _frames.Add(new
                {
                    frame,
                    elapsedSeconds = Math.Round(seconds, 3),
                    rect = new[] { rect.x, rect.y, rect.width, rect.height }
                });
            }

            internal object Write(string path) => VisualCaptureService.WritePixels(_pixels, path,
                false, _maxDimension, new Dictionary<string, object> { ["frames"] = _frames, ["frameCount"] = _frames.Count });
        }
    }
}

// Producer:Betsy
