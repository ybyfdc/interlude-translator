using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using SharpDX;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using Translumo.Configuration;
using Translumo.Processing.Exceptions;
using Translumo.Processing.Interfaces;
using Translumo.Utils;

namespace Translumo.Services
{
    public class ScreenDXCapturer : IScreenCapturer
    {
        public int CaptureAttempts { get; set; } = 5;
        public int AttemptDelayMs { get; set; } = 250;

        public RectangleF CaptureArea => _configuration.CaptureArea;

        private Factory1 _factory;
        private Adapter1 _adapter;
        private SharpDX.Direct3D11.Device _device;
        private Output _output;
        private Output1 _output1;
        private Texture2DDescription _textureDesc;
        private Texture2D _screenTexture;

        private OutputDuplication _duplicatedOutput;

        private int _width;
        private int _height;

        private bool _initialized = false;

        private readonly ScreenCaptureConfiguration _configuration;

        public ScreenDXCapturer(ScreenCaptureConfiguration configuration)
        {
            _configuration = configuration;
        }

        public void Initialize()
        {
            if (_initialized)
            {
                Dispose();
            }
            
            _factory = new Factory1();
            //Get first adapter
            _adapter = _factory.GetAdapter1(0);
            //Get device from adapter
            _device = new SharpDX.Direct3D11.Device(_adapter);
            //Get front buffer of the adapter
            _output = _adapter.GetOutput(0);
            _output1 = _output.QueryInterface<Output1>();

            // Width/Height of desktop to capture
            _width = _output.Description.DesktopBounds.Right;
            _height = _output.Description.DesktopBounds.Bottom;

            // Create Staging texture CPU-accessible
            _textureDesc = new Texture2DDescription
            {
                CpuAccessFlags = CpuAccessFlags.Read,
                BindFlags = BindFlags.None,
                Format = Format.B8G8R8A8_UNorm,
                Width = _width,
                Height = _height,
                OptionFlags = ResourceOptionFlags.None,
                MipLevels = 1,
                ArraySize = 1,
                SampleDescription = { Count = 1, Quality = 0 },
                Usage = ResourceUsage.Staging
            };
            _screenTexture = new Texture2D(_device, _textureDesc);
            _duplicatedOutput = _output1.DuplicateOutput(_device);

            _initialized = true;
        }

        public byte[] CaptureScreen()
        {
            try
            {
                if (_configuration.CaptureArea.IsEmpty)
                {
                    throw new CaptureException($"Capture area is not selected");
                }

                return MakeScreenshotInternal(_configuration.CaptureArea, 1);
            }
            catch (CaptureException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new CaptureException("Failed to capture screen", ex);
            }
        }

        public byte[] CaptureScreen(RectangleF captureArea)
        {
            try
            {
                return MakeScreenshotInternal(captureArea, 1);
            }
            catch (CaptureException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new CaptureException("Failed to capture screen", ex);
            }
        }

        public void Dispose()
        {
            _duplicatedOutput?.Dispose();
            _duplicatedOutput = null;
            _screenTexture?.Dispose();
            _screenTexture = null;
            _device?.Dispose();
            _device = null;
            _adapter?.Dispose();
            _adapter = null;
            _output?.Dispose();
            _output = null;
            _output1?.Dispose();
            _output1 = null;
            _factory?.Dispose();
            _factory = null;

            _initialized = false;
        }

        private byte[] MakeScreenshotInternal(RectangleF captureArea, int curAttempt)
        {
            for (int attempt = curAttempt; ; attempt++)
            {
                try { return CaptureFrame(captureArea); }
                catch when (attempt < CaptureAttempts) { Thread.Sleep(AttemptDelayMs); }
            }
        }

        private byte[] CaptureFrame(RectangleF captureArea)
        {
            SharpDX.DXGI.Resource screenResource = null;
            bool acquired = false;
            OutputDuplicateFrameInformation duplicateFrameInformation;

            try
            {
                // Try to get duplicated frame within given time is ms
                var resultAcquire =
                    _duplicatedOutput.TryAcquireNextFrame(100, out duplicateFrameInformation, out screenResource);
                if (!resultAcquire.Success)
                {
                    throw new CaptureException("Failed to acquire frame", resultAcquire.Code);
                }
                acquired = true;

                // copy resource into memory that can be accessed by the CPU
                using (var screenTexture2D = screenResource.QueryInterface<Texture2D>())
                    _device.ImmediateContext.CopyResource(screenTexture2D, _screenTexture);

                // Get the desktop capture texture
                var mapSource = _device.ImmediateContext.MapSubresource(_screenTexture, 0, MapMode.Read,
                    SharpDX.Direct3D11.MapFlags.None);
                try
                {
                    using var bitmap = new Bitmap(_width, _height, PixelFormat.Format32bppArgb);
                    var mapDest = bitmap.LockBits(new Rectangle(0, 0, _width, _height), ImageLockMode.WriteOnly, bitmap.PixelFormat);
                    try
                    {
                        var sourcePtr = mapSource.DataPointer;
                        var destPtr = mapDest.Scan0;
                        for (int y = 0; y < _height; y++)
                        {
                            Utilities.CopyMemory(destPtr, sourcePtr, _width * 4);
                            sourcePtr = IntPtr.Add(sourcePtr, mapSource.RowPitch);
                            destPtr = IntPtr.Add(destPtr, mapDest.Stride);
                        }
                    }
                    finally { bitmap.UnlockBits(mapDest); }
                    using var crop = bitmap.Clone(captureArea, bitmap.PixelFormat);
                    return crop.ToBytes(ImageFormat.Png);
                }
                finally { _device.ImmediateContext.UnmapSubresource(_screenTexture, 0); }
            }
            finally
            {
                try { screenResource?.Dispose(); }
                finally
                {
                    try { if (acquired) _duplicatedOutput.ReleaseFrame(); }
                    catch { }
                }
            }
        }
    }
}
