using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using Translumo.OCR;
using Translumo.OCR.WindowsOCR;

namespace Translumo.Processing.TextProcessing
{
    public static class TextRegionBuilder
    {
        public static OcrTextLine[] Build(byte[] screenshot, OcrTextLine[] detected, bool removeSpaces)
        {
            using var stream = new MemoryStream(screenshot);
            using var image = new Bitmap(stream);
            var lines = detected.Where(l => l != null && !string.IsNullOrWhiteSpace(l.Text) && l.Text.Any(char.IsLetter))
                .OrderBy(l => l.BoundingRect.Top).ThenBy(l => l.BoundingRect.Left).ToList();
            foreach (var line in lines)
            {
                var surface = TextSurfaceAnalyzer.Analyze(image, line.BoundingRect);
                line.BackgroundColor = surface.Background;
                line.ForegroundColor = surface.Foreground;
                bool measuredFont = line.SourceTextHeight > 0;
                if (!measuredFont) line.SourceTextHeight = line.BoundingRect.Height;
                bool prose = line.LayoutRect == null && line.Text.Count(char.IsLetter) >= 6;
                float visibleHeight = TextSurfaceAnalyzer.EstimateTextHeight(image, line.BoundingRect, surface, prose);
                if (measuredFont && visibleHeight >= line.SourceTextHeight * .55f)
                {
                    // The median OCR word can be entirely lowercase (only the
                    // x-height), while adjacent words include capitals/descenders.
                    // For prose, measure the full visible line instead of capping
                    // every translation at that smaller word's height. Pixel row
                    // coverage excludes isolated punctuation and narrow icons.
                    line.SourceTextHeight = prose ? visibleHeight : Math.Min(line.SourceTextHeight, visibleHeight);
                }
                line.SourceRects = new[] { line.BoundingRect };
            }
            lines.RemoveAll(l => l.Text.Count(char.IsLetter) <= 1 && l.Text.Any(char.IsDigit)
                && l.BoundingRect.Height > l.SourceTextHeight * 1.5f);
            // Punctuation-sized OCR words can split a single heading even though
            // their following text shares its baseline and its background surface.
            var rows = new List<OcrTextLine>();
            var bands = new List<List<OcrTextLine>>();
            foreach (var line in lines)
            {
                var band = bands.FirstOrDefault(b => SameRow(b[0].BoundingRect, line.BoundingRect));
                if (band == null) bands.Add(new List<OcrTextLine> { line }); else band.Add(line);
            }
            foreach (var band in bands.OrderBy(b => b.Min(l => l.BoundingRect.Top)))
            {
                OcrTextLine previous = null;
                foreach (var line in band.OrderBy(l => l.BoundingRect.Left))
                {
                    bool join = previous != null && previous.LayoutRect == null && line.LayoutRect == null
                    && SameRow(previous.BoundingRect, line.BoundingRect)
                    && Math.Min(previous.SourceTextHeight, line.SourceTextHeight) >= Math.Max(previous.SourceTextHeight, line.SourceTextHeight) * .65f
                    && line.BoundingRect.Left >= previous.BoundingRect.Right - 2
                    && line.BoundingRect.Left - previous.BoundingRect.Right <= Math.Max(previous.SourceTextHeight, line.SourceTextHeight) * 1.6f
                    && TextSurfaceAnalyzer.Distance(previous.BackgroundColor, line.BackgroundColor) <= 24;
                    if (join) Merge(previous, line, removeSpaces, false);
                    else { rows.Add(line); previous = line; }
                }
            }
            var result = new List<OcrTextLine>();
            var used = new HashSet<OcrTextLine>();
            foreach (var row in rows.OrderBy(r => r.BoundingRect.Top).ThenBy(r => r.BoundingRect.Left))
            {
                if (!used.Add(row)) continue;
                var bottom = row.BoundingRect;
                while (row.LayoutRect == null && row.SourceLineCount < 12)
                {
                    var next = rows.Where(candidate => !used.Contains(candidate) && candidate.LayoutRect == null
                        && CanJoinParagraph(bottom, candidate.BoundingRect)
                        && Math.Min(row.SourceTextHeight, candidate.SourceTextHeight) >= Math.Max(row.SourceTextHeight, candidate.SourceTextHeight) * .85f
                        && TextSurfaceAnalyzer.Distance(row.BackgroundColor, candidate.BackgroundColor) <= 24)
                        .OrderBy(candidate => candidate.BoundingRect.Top).FirstOrDefault();
                    if (next == null) break;
                    if (row.SourceLineCount == 1 && row.BoundingRect.Width < next.BoundingRect.Width * .6f
                        && row.Text.Length < next.Text.Length * .75) break;
                    if (row.SourceLineCount == 1 && row.Text.All(char.IsAscii) && next.Text.All(char.IsAscii)
                        && row.Text.Count(char.IsLetterOrDigit) < 8 && next.Text.Count(char.IsLetterOrDigit) < 8) break;
                    // Two short stand-alone labels are usually controls or metadata.
                    if (row.SourceLineCount == 1 && row.BoundingRect.Width < row.SourceTextHeight * 4
                        && next.BoundingRect.Width < next.SourceTextHeight * 4) break;
                    bottom = next.BoundingRect;
                    used.Add(next);
                    Merge(row, next, removeSpaces, true);
                }
                if (row.SourceLineCount > 1) row.IsCompact = false;
                var cover = Rectangle.Intersect(Rectangle.Ceiling(RectangleF.Inflate(row.BoundingRect, 1, 1)), new Rectangle(0, 0, image.Width, image.Height));
                var surface = TextSurfaceAnalyzer.Analyze(image, row.BoundingRect);
                row.BackgroundColor = surface.Background;
                row.BackgroundPatch = TextBackgroundRestorer.CreatePatch(image, cover, row.SourceRects, surface);
                bool canGrowInBlankSpace = row.LayoutRect == null && surface.IsUniform && row.Text.Count(char.IsLetter) >= 6;
                if (canGrowInBlankSpace)
                {
                    float rightLimit = Math.Min(image.Width, row.BoundingRect.Right + row.SourceTextHeight * 12);
                    foreach (var neighbor in lines)
                        if (neighbor.BoundingRect.Left >= row.BoundingRect.Right
                            && neighbor.BoundingRect.Top < row.BoundingRect.Bottom && neighbor.BoundingRect.Bottom > row.BoundingRect.Top)
                            rightLimit = Math.Min(rightLimit, neighbor.BoundingRect.Left - 2);
                    int right = (int)Math.Ceiling(row.BoundingRect.Right);
                    while (right < rightLimit)
                    {
                        bool clear = true;
                        for (int y = Math.Max(0, (int)row.BoundingRect.Top); y < Math.Min(image.Height, row.BoundingRect.Bottom); y += 2)
                            if (TextSurfaceAnalyzer.Distance(image.GetPixel(right, y), surface.Background) > 10) { clear = false; break; }
                        if (!clear) break;
                        right++;
                    }
                    if (right > row.BoundingRect.Right + row.SourceTextHeight)
                    {
                        // Leave breathing room before a card edge or neighboring
                        // column; original source glyphs always retain their area.
                        float safeRight = Math.Max(row.BoundingRect.Right, right - Math.Min(12, row.SourceTextHeight * .4f));
                        row.LayoutRect = RectangleF.FromLTRB(row.BoundingRect.Left, row.BoundingRect.Top, safeRight, row.BoundingRect.Bottom);
                        row.IsCompact = false;
                    }
                }
                if (canGrowInBlankSpace || row.SourceLineCount > 1
                    && (surface.IsUniform || row.SourceTextHeight <= 14 && TextSurfaceAnalyzer.Brightness(surface.Background) < 45))
                {
                    var expandedArea = row.LayoutRect ?? row.BoundingRect;
                    float bottomLimit = Math.Min(image.Height, row.BoundingRect.Bottom
                        + row.SourceTextHeight * (row.SourceLineCount > 1 ? 1.5f : .4f));
                    foreach (var neighbor in lines)
                        if (neighbor.BoundingRect.Top >= row.BoundingRect.Bottom
                            && neighbor.BoundingRect.Left < expandedArea.Right && neighbor.BoundingRect.Right > expandedArea.Left)
                            bottomLimit = Math.Min(bottomLimit, neighbor.BoundingRect.Top - 2);
                    int expandedBottom = (int)Math.Ceiling(row.BoundingRect.Bottom);
                    while (expandedBottom < bottomLimit)
                    {
                        bool clear = true;
                        int marked = 0, samples = 0;
                        for (int x = Math.Max(0, (int)expandedArea.Left); x < Math.Min(image.Width, expandedArea.Right); x += 2)
                        {
                            samples++;
                            if (TextSurfaceAnalyzer.Distance(image.GetPixel(x, expandedBottom), surface.Background) > 24) marked++;
                        }
                        clear = marked <= Math.Max(1, samples * .035);
                        if (!clear) break;
                        expandedBottom++;
                    }
                    if (expandedBottom > row.BoundingRect.Bottom)
                        row.LayoutRect = RectangleF.FromLTRB(row.BoundingRect.Left, row.BoundingRect.Top,
                            row.LayoutRect?.Right ?? row.BoundingRect.Right, expandedBottom);
                }
                result.Add(row);
            }
            return result.ToArray();
        }

        private static bool SameRow(RectangleF a, RectangleF b) => Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top) > Math.Min(a.Height, b.Height) * .55
            && Math.Abs(a.Top + a.Height / 2 - b.Top - b.Height / 2) < Math.Max(a.Height, b.Height) * .48;
        private static bool CanJoinParagraph(RectangleF previous, RectangleF next)
        {
            float height = Math.Max(previous.Height, next.Height);
            float gap = next.Top - previous.Bottom;
            return next.Top > previous.Top + height * .6f && gap >= -height * .12f && gap <= height * .7f
                && Math.Min(previous.Height, next.Height) >= height * .76f
                && Math.Abs(previous.Left - next.Left) <= height * 1.25f;
        }
        private static void Merge(OcrTextLine target, OcrTextLine next, bool removeSpaces, bool newRow)
        {
            bool latinBoundary = char.IsAsciiLetterOrDigit(target.Text[^1]) && char.IsAsciiLetterOrDigit(next.Text[0]);
            target.Text += !removeSpaces || latinBoundary ? " " + next.Text : next.Text;
            target.BoundingRect = RectangleF.Union(target.BoundingRect, next.BoundingRect);
            target.SourceTextHeight = Math.Max(target.SourceTextHeight, next.SourceTextHeight);
            target.SourceLineCount += newRow ? next.SourceLineCount : 0;
            target.SourceRects = target.SourceRects.Concat(next.SourceRects).ToArray();
        }
    }
}
