using System;
using UnityEngine;

namespace UnitySkills.Internal
{
    internal sealed class CapturePixels
    {
        private static readonly string GlyphCharacters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789#-:.";
        // Each glyph is seven rows of five bits, ordered from the top row to the bottom row.
        private static readonly string[] GlyphRows =
        {
            "0E11111F111111", "1E11111E11111E", "0F10101010100F", "1E11111111111E",
            "1F10101E10101F", "1F10101E101010", "0F10101711110F", "1111111F111111",
            "1F04040404041F", "0702020212120C", "11121418141211", "1010101010101F",
            "111B1515111111", "11191915131311", "0E11111111110E", "1E11111E101010",
            "0E11111115120D", "1E11111E141211", "0F10100E01011E", "1F040404040404",
            "1111111111110E", "11111111110A04", "11111115151B11", "11110A040A1111",
            "11110A04040404", "1F01020408101F", "0E11131519110E", "040C040404040E",
            "0E11010204081F", "1E01010601011E", "02060A121F0202", "1F10101E01011E",
            "0E10101E11110E", "1F010204080808", "0E11110E11110E", "0E11110F01010E",
            "0A0A1F0A1F0A0A", "0000001F000000", "000C0C000C0C00", "00000000000C0C"
        };

        private static readonly Color32 Ink = new Color32(255, 255, 255, 255);
        private static readonly Color32 Backing = new Color32(15, 20, 26, 255);
        private static readonly Color32 MarkColor = new Color32(0, 240, 217, 255);

        internal int Width { get; }
        internal int Height { get; }
        internal Color32[] Colors { get; }

        internal CapturePixels(int width, int height, Color32[] colors = null)
        {
            Width = width;
            Height = height;
            Colors = colors ?? new Color32[width * height];
        }

        internal static CapturePixels FromTexture(Texture2D texture) =>
            new CapturePixels(texture.width, texture.height, texture.GetPixels32());

        internal Texture2D ToTexture()
        {
            var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(Colors);
                texture.Apply(false);
                return texture;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(texture);
                throw;
            }
        }

        internal void Blit(CapturePixels source, RectInt panel)
        {
            for (int row = 0; row < source.Height; row++)
                Array.Copy(source.Colors, row * source.Width, Colors,
                    (Height - panel.yMax + row) * Width + panel.x, source.Width);
        }

        internal CapturePixels Letterbox(int width, int height)
        {
            if (Width == width && Height == height)
                return this;

            float scale = Mathf.Min((float)width / Width, (float)height / Height);
            int innerWidth = Mathf.Clamp(Mathf.RoundToInt(Width * scale), 1, width);
            int innerHeight = Mathf.Clamp(Mathf.RoundToInt(Height * scale), 1, height);
            int left = (width - innerWidth) / 2;
            int bottom = (height - innerHeight) / 2;
            var resized = new CapturePixels(width, height);
            for (int y = 0; y < innerHeight; y++)
            {
                int sourceRow = y * Height / innerHeight * Width;
                int targetRow = (y + bottom) * width + left;
                for (int x = 0; x < innerWidth; x++)
                    resized.Colors[targetRow + x] = Colors[sourceRow + x * Width / innerWidth];
            }
            return resized;
        }

        internal void Label(string text, int x, int y, RectInt clip, Color32? color = null)
        {
            int scale = Width >= 640 ? 2 : 1;
            int maxChars = (clip.xMax - x - 4) / (6 * scale);
            if (maxChars <= 0)
                return;
            text = text.ToUpperInvariant();
            int count = Math.Min(maxChars, text.Length);
            Fill(new RectInt(x, y, count * 6 * scale + 4, 7 * scale + 4), clip, Backing);
            for (int i = 0; i < count; i++)
            {
                int glyph = GlyphCharacters.IndexOf(text[i]);
                if (glyph < 0)
                    continue;
                for (int row = 0; row < 7; row++)
                {
                    int bits = Hex(GlyphRows[glyph][row * 2]) * 16 + Hex(GlyphRows[glyph][row * 2 + 1]);
                    for (int column = 0; column < 5; column++)
                        if ((bits & (16 >> column)) != 0)
                            Fill(new RectInt(x + 2 + (i * 6 + column) * scale, y + 2 + row * scale, scale, scale),
                                clip, color ?? Ink);
                }
            }
        }

        private static int Hex(char value) => value <= '9' ? value - '0' : value - 'A' + 10;

        internal void Mark(RectInt rect, int number, RectInt clip)
        {
            Border(new RectInt(rect.x - 1, rect.y - 1, rect.width + 2, rect.height + 2), clip, Backing);
            Border(rect, clip, MarkColor);
            Label("#" + number, Mathf.Min(rect.x, clip.xMax - 29), rect.y, clip, MarkColor);
        }

        private void Border(RectInt rect, RectInt clip, Color32 color)
        {
            Fill(new RectInt(rect.x, rect.y, rect.width, 1), clip, color);
            Fill(new RectInt(rect.x, rect.yMax - 1, rect.width, 1), clip, color);
            Fill(new RectInt(rect.x, rect.y, 1, rect.height), clip, color);
            Fill(new RectInt(rect.xMax - 1, rect.y, 1, rect.height), clip, color);
        }

        private void Fill(RectInt rect, RectInt clip, Color32 color)
        {
            int left = Math.Max(rect.xMin, clip.xMin);
            int right = Math.Min(rect.xMax, clip.xMax);
            for (int y = Math.Max(rect.yMin, clip.yMin); y < Math.Min(rect.yMax, clip.yMax); y++)
            {
                int row = (Height - 1 - y) * Width;
                for (int x = left; x < right; x++)
                    Colors[row + x] = color;
            }
        }
    }
}

// Producer:Betsy
