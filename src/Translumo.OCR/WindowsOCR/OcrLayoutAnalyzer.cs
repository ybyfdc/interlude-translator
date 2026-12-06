using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using OpenCvSharp;
using OpenCvSharp.Extensions;

namespace Translumo.OCR.WindowsOCR
{
    internal sealed class OcrLayoutWord
    {
        public string Text { get; set; }
        public RectangleF Bounds { get; set; }
        public bool IsLink { get; set; }
    }

    /// <summary>
    /// Keeps adjacent controls separate before words become translation requests.
    /// Only visible, enclosed outlines are treated as controls; ordinary prose uses
    /// normal word spacing and retains sentence-sized translation units.
    /// </summary>
    internal static class OcrLayoutAnalyzer
    {
        internal static OcrTextLine[] Build(Bitmap screenshot, IEnumerable<OcrLayoutWord> sourceWords,
            bool removeSpaces)
        {
            var words = sourceWords.Where(w => !string.IsNullOrWhiteSpace(w.Text)
                && w.Bounds.Width > 0 && w.Bounds.Height > 0).ToList();
            List<Rectangle> containers;
            try { containers = FindControls(screenshot); }
            catch (Exception error) when (IsOptionalVisionFailure(error))
            {
                // The system OCR still works if an optional native vision component
                // is unavailable. Spacing remains enough to separate most toolbars.
                containers = new List<Rectangle>();
            }
            var candidates = words.Select(w => new WordPlacement(w, FindControl(w.Bounds, containers)))
                .OrderBy(w => w.Word.Bounds.Top).ThenBy(w => w.Word.Bounds.Left).ToList();
            var rows = new List<List<WordPlacement>>();
            foreach (var candidate in candidates)
            {
                var row = rows.FirstOrDefault(r => SameRow(r[0].Word.Bounds, candidate.Word.Bounds));
                if (row == null) rows.Add(new List<WordPlacement> { candidate });
                else row.Add(candidate);
            }

            var result = new List<OcrTextLine>();
            var controlLines = new Dictionary<Rectangle, List<OcrTextLine>>();
            foreach (var row in rows.OrderBy(r => r.Min(w => w.Word.Bounds.Top)))
            {
                var groups = new List<List<WordPlacement>>();
                foreach (var word in row.OrderBy(w => w.Word.Bounds.Left))
                {
                    var group = groups.LastOrDefault();
                    if (group != null && CanJoin(group[^1], word)) group.Add(word);
                    else groups.Add(new List<WordPlacement> { word });
                }

                foreach (var group in groups)
                {
                    var bounds = group.Select(w => w.Word.Bounds).Aggregate(RectangleF.Union);
                    if (IsDecorativeGlyph(screenshot, group, groups)) continue;
                    var control = group[0].Control;
                    var textHeights = group.Where(w => w.Word.Text.Any(char.IsLetterOrDigit))
                        .Select(w => w.Word.Bounds.Height).DefaultIfEmpty(bounds.Height).OrderBy(h => h).ToArray();
                    var textLine = new OcrTextLine
                    {
                        Text = string.Join(removeSpaces ? string.Empty : " ", group.Select(w => w.Word.Text)),
                        BoundingRect = bounds,
                        SourceTextHeight = textHeights[(textHeights.Length - 1) / 2],
                        IsLink = group[0].Word.IsLink,
                        IsCompact = control.HasValue || (groups.Count > 1
                            && group.Count <= 8 && bounds.Width < bounds.Height * 20),
                        LayoutRect = control.HasValue ? GetSafeLabelArea(screenshot, bounds, control.Value) : null
                    };
                    result.Add(textLine);
                    if (control.HasValue)
                    {
                        if (!controlLines.TryGetValue(control.Value, out var labels))
                            controlLines[control.Value] = labels = new List<OcrTextLine>();
                        labels.Add(textLine);
                    }
                }
            }

            DivideControlRows(controlLines.Values);
            return result.ToArray();
        }

        private static void DivideControlRows(IEnumerable<List<OcrTextLine>> controls)
        {
            foreach (var labels in controls)
            {
                var rows = new List<List<OcrTextLine>>();
                foreach (var label in labels.OrderBy(l => l.BoundingRect.Top))
                {
                    var row = rows.FirstOrDefault(r => SameRow(r[0].BoundingRect, label.BoundingRect));
                    if (row == null) rows.Add(new List<OcrTextLine> { label });
                    else row.Add(label);
                }
                if (rows.Count < 2) continue;
                var rowBounds = rows.Select(r => r.Select(l => l.BoundingRect)
                    .Aggregate(RectangleF.Union)).ToArray();
                // Each original row owns the space up to the midpoint of the gap
                // to its neighbor. Two translations must not both claim the full
                // control height merely because they share the same outer border.
                for (int index = 0; index < rows.Count; index++)
                {
                    float top = index == 0 ? float.NegativeInfinity
                        : (rowBounds[index - 1].Bottom + rowBounds[index].Top) / 2f;
                    float bottom = index == rows.Count - 1 ? float.PositiveInfinity
                        : (rowBounds[index].Bottom + rowBounds[index + 1].Top) / 2f;
                    foreach (var label in rows[index])
                    {
                        var area = label.LayoutRect.Value;
                        // Never crop the source glyphs even if OCR reports unusually
                        // overlapping bounds for two visually separate rows.
                        label.LayoutRect = RectangleF.FromLTRB(area.Left,
                            Math.Min(label.BoundingRect.Top, Math.Max(area.Top, top)), area.Right,
                            Math.Max(label.BoundingRect.Bottom, Math.Min(area.Bottom, bottom)));
                    }
                }
            }
        }

        private static bool SameRow(RectangleF a, RectangleF b)
        {
            float overlap = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
            return overlap > Math.Min(a.Height, b.Height) * .48f
                && Math.Abs(a.Top + a.Height / 2 - b.Top - b.Height / 2)
                    < Math.Max(a.Height, b.Height) * .55f;
        }

        private static bool IsDecorativeGlyph(Bitmap screenshot, List<WordPlacement> group,
            List<List<WordPlacement>> groups)
        {
            if (group.Count != 1 || groups.Count < 2) return false;
            var word = group[0].Word;
            string text = word.Text.Trim();
            if (text.Length != 1) return false;
            var nearest = groups.Where(g => g != group).Select(g => g[0].Word)
                .OrderBy(w => Math.Min(Math.Abs(w.Bounds.Left - word.Bounds.Right),
                    Math.Abs(word.Bounds.Left - w.Bounds.Right))).FirstOrDefault();
            if (nearest != null && nearest.Text.All(char.IsDigit) && word.Bounds.Height > nearest.Bounds.Height * 1.5f
                && Math.Abs(nearest.Bounds.Left - word.Bounds.Right) < word.Bounds.Height * 1.5f) return true;
            if (nearest != null && !char.IsLetterOrDigit(text[0])
                && word.Bounds.Height < nearest.Bounds.Height * .65f) return true;
            if (nearest != null && word.Bounds.Width >= word.Bounds.Height * .8f && word.Bounds.Width <= word.Bounds.Height * 1.4f
                && TextSurfaceAnalyzer.Distance(TextSurfaceAnalyzer.Analyze(screenshot, word.Bounds).Background,
                    TextSurfaceAnalyzer.Analyze(screenshot, nearest.Bounds).Background) > 35)
                return true;
            var neighbor = groups.Select(g => g[0].Word).Where(w => w.Bounds.Left > word.Bounds.Right)
                .OrderBy(w => w.Bounds.Left).FirstOrDefault();
            if (neighbor == null) return false;
            float gap = neighbor.Bounds.Left - word.Bounds.Right;
            if (gap > Math.Max(word.Bounds.Height, neighbor.Bounds.Height) * 2) return false;
            // A low-contrast, square glyph immediately before a bright label is
            // usually an icon (for example the pull-request icon read as "n").
            // Retain real stand-alone English words and all normal text contrast.
            return char.IsLower(text[0]) && text is not "a" and not "i"
                && word.Bounds.Width >= word.Bounds.Height * .75f
                && word.Bounds.Width <= word.Bounds.Height * 1.4f
                && UpperForegroundBrightness(screenshot, neighbor.Bounds)
                    - UpperForegroundBrightness(screenshot, word.Bounds) > 40;
        }

        private static int UpperForegroundBrightness(Bitmap screenshot, RectangleF bounds)
        {
            var roi = Rectangle.Round(bounds);
            roi.Intersect(new Rectangle(0, 0, screenshot.Width, screenshot.Height));
            var histogram = new int[256];
            int count = 0;
            for (int y = roi.Top; y < roi.Bottom; y++)
                for (int x = roi.Left; x < roi.Right; x++)
                {
                    var pixel = screenshot.GetPixel(x, y);
                    histogram[(pixel.R * 3 + pixel.G * 6 + pixel.B) / 10]++;
                    count++;
                }
            int target = Math.Max(1, (int)(count * .12f));
            int high = 0;
            for (int value = 255; value >= 0; value--)
            {
                high += histogram[value];
                if (high >= target) return value;
            }
            return 0;
        }

        private static bool IsOptionalVisionFailure(Exception error)
        {
            return error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException
                or OpenCVException
                || error is TypeInitializationException && error.InnerException != null
                    && IsOptionalVisionFailure(error.InnerException);
        }

        private static bool CanJoin(WordPlacement previous, WordPlacement next)
        {
            if (previous.Word.IsLink != next.Word.IsLink || previous.Control != next.Control) return false;
            float gap = next.Word.Bounds.Left - previous.Word.Bounds.Right;
            float height = Math.Min(previous.Word.Bounds.Height, next.Word.Bounds.Height);
            // Even words within a large panel must not jump over a toolbar gap.
            return gap <= Math.Max(6f, height * .82f) && gap >= -height * .5f;
        }

        private static List<Rectangle> FindControls(Bitmap screenshot)
        {
            using var source = screenshot.ToMat();
            using var gray = new Mat();
            using var edges = new Mat();
            Cv2.CvtColor(source, gray, source.Channels() == 4
                ? ColorConversionCodes.BGRA2GRAY : ColorConversionCodes.BGR2GRAY);
            // Low-contrast dark-theme outlines are useful structure too.
            Cv2.Canny(gray, edges, 8, 24);
            Cv2.FindContours(edges, out OpenCvSharp.Point[][] contours, out _,
                RetrievalModes.List, ContourApproximationModes.ApproxSimple);

            var result = new List<Rectangle>();
            foreach (var contour in contours)
            {
                var box = Cv2.BoundingRect(contour);
                if (box.Width < 28 || box.Height < 18 || box.Height > 220
                    || box.Width < box.Height * 1.12 || box.Width > box.Height * 24) continue;
                // Rounded rectangles retain most of their bounding box area. Text,
                // underlines and open table separators do not enclose this much area.
                if (Cv2.ContourArea(contour) < box.Width * box.Height * .78) continue;
                var candidate = new Rectangle(box.X, box.Y, box.Width, box.Height);
                if (result.Any(r => Math.Abs(r.Left - candidate.Left) <= 3
                    && Math.Abs(r.Top - candidate.Top) <= 3
                    && Math.Abs(r.Right - candidate.Right) <= 3
                    && Math.Abs(r.Bottom - candidate.Bottom) <= 3)) continue;
                result.Add(candidate);
            }
            return result;
        }

        private static Rectangle? FindControl(RectangleF words, List<Rectangle> containers)
        {
            return containers.Where(c => c.Left + 2 <= words.Left && c.Top + 2 <= words.Top
                && c.Right - 2 >= words.Right && c.Bottom - 2 >= words.Bottom
                && c.Height >= words.Height * 1.28f && c.Height <= words.Height * 4f
                && c.Width >= words.Width + 8)
                .OrderBy(c => c.Width * c.Height).Select(c => (Rectangle?)c).FirstOrDefault();
        }

        private static RectangleF GetSafeLabelArea(Bitmap screenshot, RectangleF words, Rectangle control)
        {
            float inset = Math.Max(5, control.Height * .12f);
            float left = Math.Min(words.Left, Math.Max(control.Left + inset, words.Left - 1));
            float right = Math.Max(words.Right, control.Right - inset);
            int scanLeft = (int)Math.Ceiling(words.Right + Math.Max(4, words.Height * .2f));
            int scanRight = (int)Math.Floor(right);
            int top = (int)Math.Ceiling(control.Top + inset);
            int bottom = (int)Math.Floor(control.Bottom - inset);
            // Preserve non-text affordances such as a dropdown triangle to the right.
            // A neutral sampled background avoids interpreting a dark outline as an icon.
            var background = screenshot.GetPixel(Math.Clamp((int)left, 0, screenshot.Width - 1),
                Math.Clamp(top, 0, screenshot.Height - 1));
            for (int x = scanLeft; x + 2 < scanRight; x++)
            {
                int marked = 0;
                for (int dx = 0; dx < 3; dx++)
                    for (int y = top; y < bottom; y++)
                    {
                        var pixel = screenshot.GetPixel(x + dx, y);
                        if (Math.Max(Math.Abs(pixel.R - background.R),
                            Math.Max(Math.Abs(pixel.G - background.G), Math.Abs(pixel.B - background.B))) > 45)
                            marked++;
                    }
                if (marked < 6) continue;
                right = Math.Max(words.Right, x - Math.Max(5, inset * .8f));
                break;
            }
            return RectangleF.FromLTRB(left, Math.Min(words.Top, control.Top + inset),
                Math.Max(left + 1, right), Math.Max(words.Bottom, control.Bottom - inset));
        }

        private sealed class WordPlacement
        {
            public OcrLayoutWord Word { get; }
            public Rectangle? Control { get; }
            public WordPlacement(OcrLayoutWord word, Rectangle? control)
            { Word = word; Control = control; }
        }
    }
}
