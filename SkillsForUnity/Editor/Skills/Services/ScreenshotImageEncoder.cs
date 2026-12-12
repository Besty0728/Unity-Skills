using UnityEngine;
using UnityEditor;
using System;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnitySkills.Internal;
using Object = UnityEngine.Object;

namespace UnitySkills.Internal
{
    /// <summary>
    /// PNG downsampling + base64 encoding shared by the screenshot skills that support
    /// <c>returnImage=true</c> (camera_screenshot, camera_sceneview_screenshot, scene_screenshot):
    /// lets AI clients without filesystem access pull pixels directly from the
    /// REST response instead of having to read the file saved at <c>path</c>.
    /// </summary>
    internal static class ScreenshotImageEncoder
    {
        internal const int MinMaxDimension = 256;
        internal const int MaxMaxDimension = 4096;

        // PNG to base64 inflates size by roughly 1.33x; this cap keeps the response well below
        // SkillsHttpServer's own 10MB request body cap (MaxBodySizeBytes).
        internal const int MaxBase64Bytes = 8 * 1024 * 1024;

        internal static int ClampMaxDimension(int maxDimension) =>
            Mathf.Clamp(maxDimension, MinMaxDimension, MaxMaxDimension);

        /// <summary>
        /// Encodes an already-captured PNG as base64; downsamples first if either dimension
        /// exceeds <paramref name="maxDimension"/>. Reuses <paramref name="pngBytes"/> directly
        /// when no scaling is needed, avoiding a decode-then-encode round trip.
        /// On success returns fields to merge into the caller's response (imageBase64/imageWidth/
        /// imageHeight/imageBytes); on failure returns null and sets <paramref name="error"/> to a
        /// response-shaped error object — the caller's saved file is unaffected; only the
        /// returnImage portion of the payload fails.
        /// </summary>
        internal static Dictionary<string, object> Encode(byte[] pngBytes, int width, int height, int maxDimension, out object error)
        {
            error = null;
            if (pngBytes == null || pngBytes.Length == 0 || width <= 0 || height <= 0)
            {
                error = new { error = "No captured pixels available to encode for returnImage." };
                return null;
            }

            var clamp = ClampMaxDimension(maxDimension);
            var outBytes = pngBytes;
            int outW = width, outH = height;

            if (width > clamp || height > clamp)
            {
                Texture2D src = null, scaled = null;
                try
                {
                    src = new Texture2D(2, 2);
                    src.LoadImage(pngBytes); // This resizes src to the PNG's own dimensions

                    float scale = (float)clamp / Mathf.Max(src.width, src.height);
                    int dstW = Mathf.Max(1, Mathf.RoundToInt(src.width * scale));
                    int dstH = Mathf.Max(1, Mathf.RoundToInt(src.height * scale));

                    scaled = Downscale(src, dstW, dstH);
                    outBytes = scaled.EncodeToPNG();
                    outW = scaled.width;
                    outH = scaled.height;
                }
                finally
                {
                    if (src != null) Object.DestroyImmediate(src);
                    if (scaled != null) Object.DestroyImmediate(scaled);
                }
            }

            var base64 = System.Convert.ToBase64String(outBytes);
            if (base64.Length > MaxBase64Bytes)
            {
                error = new
                {
                    error = $"Encoded image too large ({base64.Length} base64 bytes > {MaxBase64Bytes}). The screenshot file was already saved to disk; retry returnImage with a smaller maxDimension, or omit returnImage and read the file instead.",
                    errorCode = "IMAGE_TOO_LARGE"
                };
                return null;
            }

            return new Dictionary<string, object>
            {
                ["imageBase64"] = base64,
                ["imageWidth"] = outW,
                ["imageHeight"] = outH,
                ["imageBytes"] = outBytes.Length
            };
        }

        private static Texture2D Downscale(Texture2D src, int dstW, int dstH)
        {
            var rt = RenderTexture.GetTemporary(dstW, dstH, 0, RenderTextureFormat.ARGB32);
            var prevActive = RenderTexture.active;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                var dst = new Texture2D(dstW, dstH, TextureFormat.RGB24, false);
                dst.ReadPixels(new Rect(0, 0, dstW, dstH), 0, 0);
                dst.Apply();
                return dst;
            }
            finally
            {
                RenderTexture.active = prevActive;
                RenderTexture.ReleaseTemporary(rt);
            }
        }
    }
}

// Producer:Betsy
