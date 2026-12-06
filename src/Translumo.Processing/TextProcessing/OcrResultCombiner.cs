using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Translumo.OCR;

namespace Translumo.Processing.TextProcessing
{
    /// <summary>
    /// Keeps the preferred OCR engine's segmentation and adds only independently
    /// located text from lower-priority results. Coordinates must already refer
    /// to the same screenshot, rather than each engine's scaled input image.
    /// </summary>
    public static class OcrResultCombiner
    {
        public static OcrTextLine[] Combine(IEnumerable<IEnumerable<OcrTextLine>> prioritizedResults)
        {
            if (prioritizedResults == null) return Array.Empty<OcrTextLine>();

            var accepted = new List<OcrTextLine>();
            foreach (var result in prioritizedResults)
            {
                var lines = result?.Where(IsUsable).ToArray();
                if (lines == null || lines.Length == 0) continue;

                if (accepted.Count == 0)
                {
                    // Preserve all primary segments, even when its own boxes overlap.
                    // Keeping the original objects also preserves control layout,
                    // compact-label, link and sampled-background metadata.
                    accepted.AddRange(lines);
                    continue;
                }

                foreach (var line in lines)
                    if (!accepted.Any(existing => SignificantlyOverlaps(existing.BoundingRect, line.BoundingRect)))
                        accepted.Add(line);
            }

            return accepted.OrderBy(line => line.BoundingRect.Top)
                .ThenBy(line => line.BoundingRect.Left).ToArray();
        }

        private static bool IsUsable(OcrTextLine line)
        {
            if (line == null || string.IsNullOrWhiteSpace(line.Text)) return false;
            var bounds = line.BoundingRect;
            return float.IsFinite(bounds.X) && float.IsFinite(bounds.Y)
                && float.IsFinite(bounds.Width) && float.IsFinite(bounds.Height)
                && float.IsFinite(bounds.Right) && float.IsFinite(bounds.Bottom)
                && bounds.Width > 0 && bounds.Height > 0;
        }

        private static bool SignificantlyOverlaps(RectangleF first, RectangleF second)
        {
            var width = (double)Math.Min(first.Right, second.Right) - Math.Max(first.Left, second.Left);
            var height = (double)Math.Min(first.Bottom, second.Bottom) - Math.Max(first.Top, second.Top);
            if (width <= 0 || height <= 0) return false;

            var smallerWidth = Math.Min(first.Width, second.Width);
            var smallerHeight = Math.Min(first.Height, second.Height);
            if (height < smallerHeight * .45 || width < Math.Min(3, smallerWidth * .1)) return false;

            // IoU misses duplicates when another engine joins several independent
            // buttons into one wide line. Coverage of the smaller glyph box catches
            // that containment without relying on text or enlarged LayoutRect areas.
            var smallerArea = Math.Min((double)first.Width * first.Height,
                (double)second.Width * second.Height);
            return width * height >= smallerArea * .15;
        }
    }
}
