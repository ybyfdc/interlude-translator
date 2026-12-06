using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Translumo.Processing.Overlay;

namespace Translumo.Services
{
    // Diagnostic export uses the same text layout as the real desktop overlay.
    // It reads only the explicitly supplied image, without capturing the desktop.
    internal static class OverlayPreviewRenderer
    {
        internal static OverlayTextLayoutResult[] WritePng(byte[] screenshot, IEnumerable<OverlayBlock> blocks, string path)
        {
            using var input = new MemoryStream(screenshot);
            var source = BitmapFrame.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var visibleBlocks = blocks.ToArray();
            var layouts = OverlayTextLayout.MeasureBatch(visibleBlocks, 1, 1, 1);
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
            {
                drawing.DrawImage(source, new Rect(0, 0, source.PixelWidth, source.PixelHeight));
                foreach (var block in visibleBlocks)
                {
                    var cover = block.CoverRect.Width > 0 && block.CoverRect.Height > 0 ? block.CoverRect : block.ScreenRect;
                    drawing.DrawRectangle(OverlayTextLayout.BackgroundBrush(block), null, new Rect(cover.X, cover.Y, cover.Width, cover.Height));
                }
                for (int index = 0; index < visibleBlocks.Length; index++)
                    OverlayTextLayout.Draw(drawing, layouts[index], new Point(visibleBlocks[index].ScreenRect.X, visibleBlocks[index].ScreenRect.Y));
            }
            var bitmap = new RenderTargetBitmap(source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(path);
            encoder.Save(output);
            return layouts;
        }
    }
}
