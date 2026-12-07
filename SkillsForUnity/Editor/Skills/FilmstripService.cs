using System;
using System.Collections.Generic;
using System.Globalization;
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
            return new { success = true, status = "accepted", jobId = job.jobId, kind = job.kind };
        }

        private sealed class Session
        {
            private readonly string _path;
            private readonly int _count;
            private readonly int _interval;
            private readonly float[] _seconds;
            private readonly int _maxDimension;
            private readonly double _start = EditorApplication.timeSinceStartup;
            private readonly int _firstFrame = Time.frameCount;
            private readonly List<object> _frames = new List<object>();
            private CapturePixels _sheet;
            private Vector2Int _tile;
            private int _lastFrame = -1;

            internal Session(string path, int count, int interval, float[] seconds, int maxDimension)
            {
                _path = path;
                _count = count;
                _interval = interval;
                _seconds = seconds;
                _maxDimension = maxDimension;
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
                    (_seconds != null ? elapsed < _seconds[_frames.Count] :
                        currentFrame - Math.Max(_lastFrame, _firstFrame) < (_frames.Count == 0 ? 1 : _interval)))
                    return;

                var image = ScreenCapture.CaptureScreenshotAsTexture();
                if (image == null)
                {
                    AsyncJobService.FailJob(job.jobId, "Game View pixels are unavailable. Open the Game View during Play Mode.");
                    return;
                }
                try
                {
                    Append(image, currentFrame, elapsed);
                }
                finally
                {
                    Object.DestroyImmediate(image);
                }

                if (_frames.Count == _count)
                {
                    var result = (Dictionary<string, object>)VisualCaptureService.WritePixels(_sheet, _path,
                        false, _maxDimension, new Dictionary<string, object> { ["frames"] = _frames, ["frameCount"] = _count });
                    AsyncJobService.CompleteJob(job.jobId, "Filmstrip saved.", result);
                }
                else
                {
                    job.status = "running";
                    job.currentStage = "capturing";
                    job.progressStage = "capturing";
                    job.progress = _frames.Count * 100 / _count;
                    job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    BatchPersistence.UpsertJob(job);
                }
            }

            private void Append(Texture2D image, int frame, double seconds)
            {
                if (_sheet == null)
                {
                    int rows = (_count + Columns - 1) / Columns;
                    _tile = VisualCaptureService.PanelSize(image.width, image.height, Columns, rows, _maxDimension);
                    _sheet = new CapturePixels(_tile.x * Columns, _tile.y * rows);
                }

                var rect = VisualCaptureService.TileRect(_frames.Count, Columns, _tile);
                _sheet.Blit(CapturePixels.FromTexture(image).Letterbox(_tile.x, _tile.y), rect);
                _sheet.Label(seconds.ToString("0.00", CultureInfo.InvariantCulture) + "s", rect.x + 4, rect.y + 4, rect);
                _frames.Add(new
                {
                    frame,
                    elapsedSeconds = Math.Round(seconds, 3),
                    rect = new[] { rect.x, rect.y, rect.width, rect.height }
                });
                _lastFrame = frame;
            }
        }
    }
}

// Producer:Betsy
