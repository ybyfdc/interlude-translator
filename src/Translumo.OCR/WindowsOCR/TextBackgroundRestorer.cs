using System;
using System.Collections.Generic;
using System.Drawing;
using OpenCvSharp;
using OpenCvSharp.Extensions;

namespace Translumo.OCR.WindowsOCR
{
    public static class TextBackgroundRestorer
    {
        // Restore only likely glyph pixels. Everything beyond the source glyph
        // rectangles remains a copy of the supplied screenshot, including photos.
        public static byte[] CreatePatch(Bitmap image, Rectangle cover, IReadOnlyList<RectangleF> glyphs, TextSurface surface)
        {
            if (surface.IsUniform || cover.Width < 2 || cover.Height < 2) return null;
            try
            {
                var padded = Rectangle.Intersect(Rectangle.Inflate(cover, 8, 8), new Rectangle(0, 0, image.Width, image.Height));
                using var bitmap = image.Clone(padded, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                using var original = bitmap.ToMat();
                using var mask = new Mat(original.Size(), MatType.CV_8UC1, Scalar.Black);
                bool lightInk = TextSurfaceAnalyzer.Brightness(surface.Foreground) >= TextSurfaceAnalyzer.Brightness(surface.Background);
                foreach (var glyph in glyphs)
                {
                    var rect = Rectangle.Intersect(Rectangle.Ceiling(glyph), padded);
                    for (int y = rect.Top; y < rect.Bottom; y++)
                        for (int x = rect.Left; x < rect.Right; x++)
                        {
                            var pixel = bitmap.GetPixel(x - padded.Left, y - padded.Top);
                            double brightness = TextSurfaceAnalyzer.Brightness(pixel);
                            bool likelyInk = TextSurfaceAnalyzer.Distance(pixel, surface.Foreground) < 105
                                && (lightInk ? brightness > TextSurfaceAnalyzer.Brightness(surface.Background) + 28
                                    : brightness < TextSurfaceAnalyzer.Brightness(surface.Background) - 28);
                            if (likelyInk) mask.Set(y - padded.Top, x - padded.Left, (byte)255);
                        }
                }
                using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new OpenCvSharp.Size(3, 3));
                Cv2.Dilate(mask, mask, kernel);
                using var restored = new Mat();
                Cv2.Inpaint(original, mask, restored, 3, InpaintMethod.Telea);
                using var patch = new Mat(restored, new OpenCvSharp.Rect(cover.Left - padded.Left, cover.Top - padded.Top, cover.Width, cover.Height));
                return patch.ToBytes(".png");
            }
            catch (Exception error) when (error is DllNotFoundException or TypeInitializationException
                or BadImageFormatException or OpenCVException or EntryPointNotFoundException)
            { return null; }
        }
    }
}
