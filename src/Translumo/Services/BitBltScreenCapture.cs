using System;
using System.Drawing;
using System.Drawing.Imaging;
using Translumo.Configuration;
using Translumo.Processing.Exceptions;
using Translumo.Processing.Interfaces;
using Translumo.Utils;

namespace Translumo.Services
{
    public class BitBltScreenCapture : IScreenCapturer
    {
        private readonly ScreenCaptureConfiguration _configuration;
        public RectangleF CaptureArea => _configuration.CaptureArea;
        public int CaptureAttempts { get; set; } = 1;
        public BitBltScreenCapture(ScreenCaptureConfiguration configuration) => _configuration = configuration;
        public void Initialize() { }
        public void Dispose() { }
        public byte[] CaptureScreen() => CaptureScreen(CaptureArea);
        public byte[] CaptureScreen(RectangleF captureArea)
        {
            var area = Rectangle.Round(captureArea);
            if (area.Width <= 0 || area.Height <= 0) throw new CaptureException("Capture area is not selected");
            try
            {
                // Capture only the selected physical-pixel rectangle; negative monitor origins are valid.
                using var bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
                using (var graphics = Graphics.FromImage(bitmap))
                    graphics.CopyFromScreen(area.Left, area.Top, 0, 0, area.Size, CopyPixelOperation.SourceCopy);
                return bitmap.ToBytes(ImageFormat.Png);
            }
            catch (Exception ex) { throw new CaptureException("Failed to capture screen", ex); }
        }
    }
}
