using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Translumo.Processing.Overlay
{
    /// <summary>
    /// Measures FormattedText and freezes its exact glyph outlines, so the final
    /// overlay cannot disagree about wrapping, line height or font fallback.
    /// All returned measurements are in WPF device-independent pixels.
    /// </summary>
    public static class OverlayTextLayout
    {
        private const double LineHeightRatio = 1.2;
        private static readonly Typeface Typeface = new Typeface(new FontFamily("Microsoft YaHei UI, Segoe UI, Global User Interface"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        public static FrameworkElement CreateElement(OverlayTextLayoutResult layout) => new TranslatedTextElement(layout);

        public static Brush BackgroundBrush(OverlayBlock block)
        {
            if (block.BackgroundPatch is { Length: > 0 })
            {
                using var stream = new MemoryStream(block.BackgroundPatch);
                var bitmap = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                bitmap.Freeze();
                var image = new ImageBrush(bitmap) { Stretch = Stretch.Fill }; image.Freeze(); return image;
            }
            var brush = new SolidColorBrush(block.Background); brush.Freeze(); return brush;
        }

        // Match peers near their original source scale. A crowded translation may
        // need its own smaller size, but must not shrink all the roomy headings.
        public static OverlayTextLayoutResult[] MeasureBatch(IReadOnlyList<OverlayBlock> blocks, double dpiX, double dpiY, double pixelsPerDip)
        {
            var result = blocks.Select(b => Measure(b, dpiX, dpiY, pixelsPerDip)).ToArray();
            var grouped = new HashSet<int>();
            for (int i = 0; i < blocks.Count; i++)
            {
                if (!grouped.Add(i) || result[i].FontSize <= 0) continue;
                var peers = Enumerable.Range(i, blocks.Count - i).Where(j => j == i || !grouped.Contains(j)
                    && blocks[j].IsCompact == blocks[i].IsCompact
                    && (blocks[j].SourceLineCount > 1) == (blocks[i].SourceLineCount > 1)
                    && blocks[j].SourceTextHeight >= blocks[i].SourceTextHeight * .88
                    && blocks[j].SourceTextHeight <= blocks[i].SourceTextHeight * 1.12
                    && blocks[j].ScreenRect.Width >= blocks[i].ScreenRect.Width * .6
                    && blocks[j].ScreenRect.Width <= blocks[i].ScreenRect.Width * 1.67).ToArray();
                foreach (int j in peers) grouped.Add(j);
                var readable = peers.Where(j => result[j].FontSize >= result[j].PreferredFontSize * .85).ToArray();
                if (readable.Length < 2) continue;
                double common = Math.Floor(readable.Min(j => result[j].FontSize) * 2) / 2;
                foreach (int j in readable)
                    result[j] = MeasureCore(blocks[j], dpiX, dpiY, pixelsPerDip, common);
            }
            return result;
        }

        public static FrameworkElement CreateElement(OverlayBlock block, double dpiX,
            double dpiY, double pixelsPerDip)
        {
            if (block == null) throw new ArgumentNullException(nameof(block));
            return new TranslatedTextElement(Measure(block, dpiX, dpiY, pixelsPerDip));
        }

        /// <summary>
        /// Draws an already measured translation synchronously, without requiring a
        /// loaded window, layout pass or dispatcher render callback. The supplied
        /// origin is the text rectangle's top-left corner in the target drawing's DIP.
        /// The live overlay element and diagnostic bitmap use this same drawing path.
        /// </summary>
        public static void Draw(DrawingContext drawingContext, OverlayTextLayoutResult layout,
            Point origin)
        {
            if (drawingContext == null) throw new ArgumentNullException(nameof(drawingContext));
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            if (layout.TextGeometry == null || layout.Width <= 0 || layout.Height <= 0) return;
            drawingContext.PushClip(new RectangleGeometry(new Rect(origin.X, origin.Y,
                layout.Width, layout.Height)));
            drawingContext.PushTransform(new TranslateTransform(origin.X, origin.Y));
            drawingContext.DrawGeometry(layout.Foreground, null, layout.TextGeometry);
            drawingContext.Pop();
            drawingContext.Pop();
        }

        public static OverlayTextLayoutResult Measure(OverlayBlock block, double dpiX,
            double dpiY, double pixelsPerDip)
            => MeasureCore(block, dpiX, dpiY, pixelsPerDip, double.PositiveInfinity);

        private static OverlayTextLayoutResult MeasureCore(OverlayBlock block, double dpiX,
            double dpiY, double pixelsPerDip, double maximumSize)
        {
            if (block == null) throw new ArgumentNullException(nameof(block));
            dpiX = PositiveOrOne(dpiX);
            dpiY = PositiveOrOne(dpiY);
            pixelsPerDip = PositiveOrOne(pixelsPerDip);
            double width = Nonnegative(block.ScreenRect.Width / dpiX);
            double height = Nonnegative(block.ScreenRect.Height / dpiY);
            // Padding shrinks for tiny labels instead of consuming their whole area.
            double paddingX = Math.Min(block.IsCompact ? 2 : 1, width * 0.08);
            double paddingY = Math.Min(0.75, height * 0.06);
            double innerWidth = Math.Max(0, width - 2 * paddingX);
            double innerHeight = Math.Max(0, height - 2 * paddingY);
            string text = (block.Translation ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
            if (block.IsCompact) text = text.Replace('\n', ' ');
            double sourceHeight = block.SourceTextHeight > 0
                ? block.SourceTextHeight / dpiY
                : height;
            // OCR reports visible source glyph height rather than its font's em
            // size. CJK em size must be slightly larger to preserve that readable
            // height; the exact outlines below still constrain it to the region.
            double preferredSize = Math.Min(56, Math.Max(0.01, sourceHeight * 1.2));
            preferredSize = Math.Min(preferredSize, maximumSize);
            bool rtl = block.RightToLeft || IsRightToLeft(text);

            var result = new OverlayTextLayoutResult
            {
                Text = text,
                Width = width,
                Height = height,
                AvailableWidth = innerWidth,
                AvailableHeight = innerHeight,
                PaddingX = paddingX,
                PaddingY = paddingY
            };
            result.PreferredFontSize = preferredSize;
            result.RightToLeft = rtl;
            if (text.Length == 0 || innerWidth <= 0 || innerHeight <= 0) return result;

            var brush = new SolidColorBrush(block.TextColor);
            brush.Freeze();
            // Keep the familiar one-line control label unless it would need a much
            // smaller font than two complete lines of the same translation.
            Candidate selected;
            if (block.IsCompact)
            {
                var single = Fit(text, preferredSize, innerWidth, innerHeight, false,
                    true, 1, brush, pixelsPerDip, rtl);
                selected = single;
                if (single.FontSize < preferredSize * 0.78)
                {
                    var twoLines = Fit(text, preferredSize, innerWidth, innerHeight,
                        true, true, 2, brush, pixelsPerDip, rtl);
                    if (twoLines.FontSize > single.FontSize * 1.12) selected = twoLines;
                }
            }
            else
            {
                selected = Fit(text, preferredSize, innerWidth, innerHeight,
                    true, false, int.MaxValue, brush, pixelsPerDip, rtl);
            }

            result.FontSize = selected.FontSize;
            result.LineCount = selected.LineCount;
            result.TextWidth = selected.GlyphBounds.Width;
            result.TextHeight = selected.GlyphBounds.Height;
            result.IsWrapped = selected.Wrapped;
            result.Formatted = selected.Formatted;
            result.OffsetX = !block.IsCompact
                ? paddingX + (rtl ? Math.Max(0, innerWidth - result.TextWidth) : 0)
                : paddingX + Math.Max(0, (innerWidth - result.TextWidth) / 2);
            result.OffsetY = paddingY + (block.SourceLineCount > 1 ? 0 : Math.Max(0, (innerHeight - result.TextHeight) / 2));
            // Resolve glyph outlines while measuring. Retained DrawText commands can
            // defer font/glyph resources until a later render pass; frozen geometry
            // remains self-contained when an offscreen diagnostic exits immediately.
            // Ignore the font's invisible ascender/descender margins. Position the
            // visible outlines, not the line box, inside the safe text rectangle.
            result.TextGeometry = selected.Geometry.IsFrozen ? selected.Geometry.Clone() : selected.Geometry;
            result.TextGeometry.Transform = new TranslateTransform(
                result.OffsetX - selected.GlyphBounds.X,
                result.OffsetY - selected.GlyphBounds.Y);
            result.TextGeometry.Freeze();
            result.Foreground = brush;
            return result;
        }

        private static Candidate Fit(string text, double preferredSize, double width,
            double height, bool wrapped, bool centered, int maxLines, Brush brush,
            double pixelsPerDip, bool rightToLeft)
        {
            Candidate At(double size)
            {
                var formatted = new FormattedText(text, CultureInfo.CurrentUICulture,
                    rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, Typeface, size, brush, pixelsPerDip)
                {
                    LineHeight = size * LineHeightRatio,
                    Trimming = TextTrimming.None
                };
                if (wrapped)
                {
                    formatted.MaxTextWidth = width;
                    formatted.TextAlignment = centered ? TextAlignment.Center : rightToLeft ? TextAlignment.Right : TextAlignment.Left;
                }
                int lines = Math.Max(1, (int)Math.Ceiling(formatted.Height / formatted.LineHeight - 0.001));
                var geometry = formatted.BuildGeometry(new Point(0, 0));
                return new Candidate(formatted, geometry, size, lines, wrapped);
            }

            bool Fits(Candidate item) => item.LineCount <= maxLines
                && item.GlyphBounds.Width <= width + 0.001
                && item.GlyphBounds.Height <= height + 0.001;

            var natural = At(preferredSize);
            if (Fits(natural)) return natural;

            // No fixed 6px minimum: that overflowed small buttons. Even tiny labels
            // must retain their full translation within the available rectangle.
            double low = Math.Min(1, preferredSize);
            var best = At(low);
            while (!Fits(best) && low > 0.00001)
            {
                low /= 2;
                best = At(low);
            }
            double high = preferredSize;
            for (int iteration = 0; iteration < 24; iteration++)
            {
                double middle = (low + high) / 2;
                var candidate = At(middle);
                if (Fits(candidate))
                {
                    low = middle;
                    best = candidate;
                }
                else high = middle;
            }
            return best;
        }

        private static double PositiveOrOne(double value) => double.IsFinite(value) && value > 0 ? value : 1;
        private static bool IsRightToLeft(string text)
        {
            int rtl = 0, other = 0;
            foreach (char c in text)
                if (char.IsLetter(c)) { if (c is >= '\u0590' and <= '\u08ff' or >= '\ufb1d' and <= '\ufefc') rtl++; else other++; }
            return rtl > 0 && rtl >= other;
        }
        private static double Nonnegative(double value) => double.IsFinite(value) ? Math.Max(0, value) : 0;

        private sealed class Candidate
        {
            public Candidate(FormattedText formatted, Geometry geometry, double fontSize, int lineCount, bool wrapped)
            {
                Formatted = formatted;
                Geometry = geometry;
                GlyphBounds = geometry.Bounds.IsEmpty ? new Rect(0, 0, 0, 0) : geometry.Bounds;
                FontSize = fontSize;
                LineCount = lineCount;
                Wrapped = wrapped;
            }
            public FormattedText Formatted { get; }
            public Geometry Geometry { get; }
            public Rect GlyphBounds { get; }
            public double FontSize { get; }
            public int LineCount { get; }
            public bool Wrapped { get; }
        }

        private sealed class TranslatedTextElement : FrameworkElement
        {
            private readonly OverlayTextLayoutResult _layout;

            public TranslatedTextElement(OverlayTextLayoutResult layout)
            {
                _layout = layout;
                Width = layout.Width;
                Height = layout.Height;
                ClipToBounds = true;
                IsHitTestVisible = false;
                ToolTip = layout.Text;
            }

            protected override void OnRender(DrawingContext drawingContext)
            {
                base.OnRender(drawingContext);
                Draw(drawingContext, _layout, new Point(0, 0));
            }
        }
    }

    public sealed class OverlayTextLayoutResult
    {
        public string Text { get; internal set; } = string.Empty;
        public double Width { get; internal set; }
        public double Height { get; internal set; }
        public double AvailableWidth { get; internal set; }
        public double AvailableHeight { get; internal set; }
        public double FontSize { get; internal set; }
        public double PreferredFontSize { get; internal set; }
        public bool RightToLeft { get; internal set; }
        public int LineCount { get; internal set; }
        public double TextWidth { get; internal set; }
        public double TextHeight { get; internal set; }
        public bool IsWrapped { get; internal set; }
        public double PaddingX { get; internal set; }
        public double PaddingY { get; internal set; }
        public double OffsetX { get; internal set; }
        public double OffsetY { get; internal set; }
        internal FormattedText Formatted { get; set; }
        internal Geometry TextGeometry { get; set; }
        internal Brush Foreground { get; set; }
    }
}
