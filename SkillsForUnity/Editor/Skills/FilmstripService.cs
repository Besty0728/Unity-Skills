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
            if (!EditorApplication.isPlaying || EditorApplication.isPaused)
                return VisualCaptureService.Invalid("action", "Filmstrip requires running, unpaused Play Mode.");
            if (!VisualCaptureService.HasGraphics) return VisualCaptureService.GraphicsUnavailable();

            var session = new Session(path, frameCount, frameInterval, seconds, maxDimension);
            var job = AsyncJobService.StartTransientJob(JobKind, "Capturing a Game View filmstrip.", session.Tick);
            return new { success = true, status = "accepted", jobId = job.jobId, kind = job.kind, waitUrl = AsyncJobService.BuildWaitUrl(job.jobId) };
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

        private sealed class Session
        {
            private readonly string _path;
            private readonly int _count;
            private readonly int _interval;
            private readonly float[] _seconds;
            private readonly double _start = EditorApplication.timeSinceStartup;
            private readonly int _firstFrame = Time.frameCount;
            private readonly Sheet _sheet;
            private int _lastFrame = -1;

            internal Session(string path, int count, int interval, float[] seconds, int maxDimension)
            {
                _path = path;
                _count = count;
                _interval = interval;
                _seconds = seconds;
                _sheet = new Sheet(count, maxDimension);
            }

            internal void Tick(BatchJobRecord job)
            {
                if (!EditorApplication.isPlaying)
                {
                    AsyncJobService.FailJob(job.jobId, "Play Mode ended before the filmstrip was complete.");
                    return;
                }
                var elapsed = EditorApplication.timeSinceStartup - _start;
                if (elapsed >= 150)
                {
                    AsyncJobService.FailJob(job.jobId, "Timed out waiting for the requested Game View frames.");
                    return;
                }
                int currentFrame = Time.frameCount;
                if (EditorApplication.isPaused || currentFrame <= _lastFrame ||
                    (_seconds != null ? elapsed < _seconds[_sheet.Count] :
                        currentFrame - Math.Max(_lastFrame, _firstFrame) < (_sheet.Count == 0 ? 1 : _interval)))
                    return;

                var image = ScreenCapture.CaptureScreenshotAsTexture();
                if (image == null)
                {
                    AsyncJobService.FailJob(job.jobId, "Game View pixels are unavailable. Open the Game View during Play Mode.");
                    return;
                }
                try
                {
                    _sheet.Append(image, currentFrame, elapsed);
                    _lastFrame = currentFrame;
                }
                finally
                {
                    Object.DestroyImmediate(image);
                }

                if (_sheet.Count == _count)
                {
                    var result = (Dictionary<string, object>)_sheet.Write(_path);
                    AsyncJobService.CompleteJob(job.jobId, "Filmstrip saved.", result);
                }
                else
                {
                    job.status = "running";
                    job.currentStage = "capturing";
                    job.progressStage = "capturing";
                    job.progress = _sheet.Count * 100 / _count;
                    job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    BatchPersistence.UpsertJob(job);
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
