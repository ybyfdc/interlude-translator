using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace Translumo.OCR.WindowsOCR
{
    public readonly record struct TextSurface(Color Background, Color Foreground, bool IsUniform);

    /// <summary>Surrounding pixels have more votes than dense text strokes.</summary>
    public static class TextSurfaceAnalyzer
    {
        public static TextSurface Analyze(Bitmap image, RectangleF bounds)
        {
            var rect = Rectangle.Intersect(Rectangle.Ceiling(bounds), new Rectangle(0, 0, image.Width, image.Height));
            if (rect.Width == 0 || rect.Height == 0) return new TextSurface(Color.White, Color.Black, true);
            var samples = new List<(Color Color, int Weight)>();
            var ring = new List<Color>();
            void Add(int x, int y, int weight, bool outer)
            {
                if (x < 0 || y < 0 || x >= image.Width || y >= image.Height) return;
                var color = image.GetPixel(x, y);
                samples.Add((color, weight));
                if (outer) ring.Add(color);
            }
            int margin = Math.Clamp((int)(rect.Height * .13), 2, 4);
            for (int offset = 1; offset <= margin; offset++)
            {
                for (int x = rect.Left; x < rect.Right; x += 2)
                { Add(x, rect.Top - offset, 4, true); Add(x, rect.Bottom - 1 + offset, 4, true); }
                for (int y = rect.Top; y < rect.Bottom; y += 2)
                { Add(rect.Left - offset, y, 3, true); Add(rect.Right - 1 + offset, y, 3, true); }
            }
            var inside = new List<Color>();
            for (int y = rect.Top; y < rect.Bottom; y += 2)
                for (int x = rect.Left; x < rect.Right; x += 2)
                { var color = image.GetPixel(x, y); samples.Add((color, 1)); inside.Add(color); }
            int Key(Color c) => (c.R / 16 << 8) | (c.G / 16 << 4) | c.B / 16;
            var dominant = samples.GroupBy(s => Key(s.Color)).OrderByDescending(g => g.Sum(s => s.Weight)).First();
            int total = dominant.Sum(s => s.Weight);
            var background = Color.FromArgb(dominant.Sum(s => s.Color.R * s.Weight) / total,
                dominant.Sum(s => s.Color.G * s.Weight) / total, dominant.Sum(s => s.Color.B * s.Weight) / total);
            var exact = dominant.GroupBy(s => s.Color.ToArgb()).OrderByDescending(g => g.Sum(s => s.Weight)).First();
            if (exact.Sum(s => s.Weight) >= total * .3) background = Color.FromArgb(exact.Key);
            var ink = inside.Where(c => Distance(c, background) > 65).GroupBy(Key)
                .OrderByDescending(g => g.Count()).FirstOrDefault();
            var foreground = ink == null ? (Brightness(background) > 128 ? Color.FromArgb(20, 20, 20) : Color.FromArgb(240, 240, 240))
                : Color.FromArgb((int)ink.Average(c => c.R), (int)ink.Average(c => c.G), (int)ink.Average(c => c.B));
            if (Math.Max(foreground.R, Math.Max(foreground.G, foreground.B)) - Math.Min(foreground.R, Math.Min(foreground.G, foreground.B)) > 35)
            {
                int columns = 0, coloredColumns = 0;
                for (int x = rect.Left; x < rect.Right; x += 2)
                {
                    columns++;
                    for (int y = rect.Top; y < rect.Bottom; y += 2)
                        if (Distance(image.GetPixel(x, y), foreground) < 45) { coloredColumns++; break; }
                }
                // A colored publisher logo at the left edge must not recolor its
                // entire adjacent white caption. Real colored text spans its line.
                if (coloredColumns < columns * .35)
                {
                    var neutral = inside.Where(c => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) <= 35
                        && Distance(c, background) > 65).GroupBy(Key).OrderByDescending(g => g.Count()).FirstOrDefault();
                    foreground = neutral == null ? (Brightness(background) > 128 ? Color.Black : Color.White)
                        : Color.FromArgb((int)neutral.Average(c => c.R), (int)neutral.Average(c => c.G), (int)neutral.Average(c => c.B));
                }
            }
            bool uniform = ring.Count == 0 || ring.Count(c => Distance(c, background) <= 22) >= ring.Count * .83;
            return new TextSurface(background, foreground, uniform);
        }

        public static int Distance(Color first, Color second) => Math.Max(Math.Abs(first.R - second.R),
            Math.Max(Math.Abs(first.G - second.G), Math.Abs(first.B - second.B)));
        public static double Brightness(Color color) => color.R * .299 + color.G * .587 + color.B * .114;

        public static float EstimateTextHeight(Bitmap image, RectangleF bounds, TextSurface surface, bool includeExtenders = false)
        {
            var rect = Rectangle.Intersect(Rectangle.Ceiling(bounds), new Rectangle(0, 0, image.Width, image.Height));
            if (rect.Width < 1 || rect.Height < 1) return 0;
            var rows = new int[rect.Height];
            for (int y = 0; y < rect.Height; y++)
                for (int x = rect.Left; x < rect.Right; x++)
                {
                    var pixel = image.GetPixel(x, rect.Top + y);
                    if (Distance(pixel, surface.Foreground) < 52 && Distance(pixel, surface.Background) > 65) rows[y]++;
                }
            int peak = rows.Max();
            if (peak < 2) return 0;
            // On a long Latin line the lowercase body dominates the histogram.
            // Ascenders/descenders have fewer pixels but still define its readable
            // scale. Short labels retain the stricter icon-resistant threshold.
            int threshold = Math.Max(2, (int)Math.Ceiling(peak * (includeExtenders ? .04 : .22)));
            int first = Array.FindIndex(rows, count => count >= threshold);
            int last = Array.FindLastIndex(rows, count => count >= threshold);
            return first >= 0 ? last - first + 2 : 0;
        }
    }
}
