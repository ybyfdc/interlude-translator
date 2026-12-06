using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Translumo.Infrastructure;
using Translumo.Infrastructure.Language;
using Translumo.OCR;
using Translumo.OCR.Configuration;
using Translumo.OCR.WindowsOCR;
using Translumo.Processing;
using Translumo.Processing.Configuration;
using Translumo.Processing.Interfaces;
using Translumo.Processing.Overlay;
using Translumo.Processing.TextProcessing;
using Translumo.Translation;
using Translumo.Translation.Configuration;
using Translumo.TTS;
using Translumo.Utils;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace Translumo.Services
{
    // Explicit offline resource audit. Uses generated public text, actual Windows
    // OCR/background restoration/WPF drawing, and a local translator. It neither
    // captures the desktop nor calls an API, installs hooks, or writes image files.
    internal static class MemoryDiagnosticRunner
    {
        internal static async Task RunAsync(IServiceProvider services, string[] args)
        {
            string Option(string name) { int at = Array.IndexOf(args, name); return at >= 0 && at + 1 < args.Length ? args[at + 1] : null; }
            string output = Option("--diagnose-output") ?? AppContext.BaseDirectory;
            Directory.CreateDirectory(output);
            int iterations = int.TryParse(Option("--memory-iterations"), out var value) ? Math.Clamp(value, 10, 300) : 60;
            var samples = new List<object>();
            int finished = 0;
            string failure = null;
            using var image = new Bitmap(960, 360);
            using (var graphics = Graphics.FromImage(image))
            using (var gradient = new System.Drawing.Drawing2D.LinearGradientBrush(new System.Drawing.Rectangle(0, 0, image.Width, image.Height),
                System.Drawing.Color.FromArgb(12, 17, 23), System.Drawing.Color.FromArgb(100, 125, 155), 0f))
            using (var font = new Font("Arial", 26))
            {
                graphics.FillRectangle(gradient, 0, 0, image.Width, image.Height);
                graphics.DrawString("Welcome to GitHub", font, System.Drawing.Brushes.White, 30, 30);
                graphics.DrawString("Read the latest updates and community news", font, System.Drawing.Brushes.White, 30, 105);
                graphics.DrawString("Screenshot memory resource check", font, System.Drawing.Brushes.White, 30, 180);
            }
            byte[] png = image.ToBytes(ImageFormat.Png);
            int tiffBytes = image.ToBytes(ImageFormat.Tiff).Length;
            bool pngHeader = png.Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            var capture = new TrackedCaptureFactory(png);
            var renderer = new MemoryRenderer(image.Width, image.Height);
            var chat = new MemoryChat();
            var config = new TranslationConfiguration { TranslateFromLang = Languages.English, TranslateToLang = Languages.Chinese };
            var ocr = new OcrGeneralConfiguration { OcrConfigurations = new OcrConfiguration[] { new WindowsOCRConfiguration { Enabled = true } } };
            using var processing = new TranslationProcessingService(capture, chat, services.GetRequiredService<OcrEnginesFactory>(),
                new LocalFactory(services.GetRequiredService<LanguageService>(), services.GetRequiredService<ILogger<TranslatorFactory>>()),
                services.GetRequiredService<TtsFactory>(), services.GetRequiredService<TtsConfiguration>(), services.GetRequiredService<TextDetectionProvider>(),
                config, ocr, services.GetRequiredService<TextResultCacheService>(), services.GetRequiredService<TextProcessingConfiguration>(),
                renderer, services.GetRequiredService<ILogger<TranslationProcessingService>>());
            TaskCompletionSource<bool> completed = null;
            processing.StateChanged += state =>
            {
                if (state == SnapshotState.Showing) completed?.TrySetResult(true);
                if (state == SnapshotState.Failed) completed?.TrySetResult(false);
            };
            int baselineAlive = -1;
            const int warmup = 10;
            try
            {
                if (!pngHeader || png.Length >= tiffBytes) throw new InvalidOperationException("PNG encoding regression.");
                for (int index = 1; index <= warmup + iterations; index++)
                {
                    completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    processing.ProcessOnce(new RectangleF(0, 0, image.Width, image.Height));
                    if (!await completed.Task.WaitAsync(TimeSpan.FromSeconds(30))) throw new InvalidOperationException(chat.LastError ?? "Memory replay failed.");
                    await Task.Delay(35);
                    if (index == warmup || index > warmup && (index - warmup) % 10 == 0)
                    {
                        // Diagnostic only: prove reachability, not a production GC policy.
                        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
                        GC.WaitForPendingFinalizers();
                        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
                        using var process = Process.GetCurrentProcess();
                        int alive = capture.Buffers.Count(reference => reference.IsAlive);
                        baselineAlive = alive;
                        samples.Add(new { Iteration = index - warmup, RawScreenshotsAlive = alive, ActiveCapturers = capture.Active,
                            ManagedMiB = Math.Round(GC.GetTotalMemory(false) / 1048576d, 2), PrivateMiB = Math.Round(process.PrivateMemorySize64 / 1048576d, 2),
                            WorkingSetMiB = Math.Round(process.WorkingSet64 / 1048576d, 2), Handles = process.HandleCount,
                            GdiObjects = GetGuiResources(process.Handle, 0), PatchRenders = renderer.PatchRenders });
                        if (alive != 0 || capture.Active != 0) throw new InvalidOperationException("Raw screenshot/capture resources remain rooted while showing.");
                    }
                    processing.StopProcessing();
                    await Task.Delay(15);
                    if (renderer.ChildCount != 0) throw new InvalidOperationException("Withdrawal retained overlay visuals.");
                    if (index > warmup) finished++;
                }
            }
            catch (Exception error) { failure = error.Message; }
            finally { processing.StopProcessing(); }
            var report = new { Timestamp = DateTimeOffset.Now, Success = failure == null && finished == iterations && renderer.PatchRenders > 0,
                Error = failure, Note = "Offline generated image, actual Windows OCR and WPF; local test translations, no API/desktop capture/image files. Forced GC only measures object reachability in this diagnostic.",
                Warmup = warmup, Iterations = finished, CapturedFrames = capture.Buffers.Count, CapturersCreated = capture.Created,
                CapturersDisposed = capture.Disposed, ActiveCapturers = capture.Active, RawScreenshotsAlive = baselineAlive,
                OverlayVisualsAfterWithdrawal = renderer.ChildCount, PatchRenders = renderer.PatchRenders,
                PngHeaderCorrect = pngHeader, PngBytes = png.Length, TiffBytes = tiffBytes, Samples = samples };
            await File.WriteAllTextAsync(Path.Combine(output, "memory-diagnostic.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        }

        [DllImport("user32.dll")] private static extern uint GetGuiResources(IntPtr process, uint flags);

        private sealed class TrackedCaptureFactory : ICapturerFactory
        {
            private readonly byte[] _template;
            internal readonly ConcurrentQueue<WeakReference> Buffers = new();
            internal int Created, Disposed, Active;
            internal TrackedCaptureFactory(byte[] template) => _template = template;
            public IScreenCapturer CreateCapturer(bool reliable) { Interlocked.Increment(ref Created); Interlocked.Increment(ref Active); return new Frame(this); }
            private sealed class Frame : IScreenCapturer
            {
                private readonly TrackedCaptureFactory _owner;
                private bool _disposed;
                internal Frame(TrackedCaptureFactory owner) => _owner = owner;
                public int CaptureAttempts { get; set; } = 1;
                public RectangleF CaptureArea => new(0, 0, 960, 360);
                public void Initialize() { }
                public byte[] CaptureScreen() { var copy = (byte[])_owner._template.Clone(); _owner.Buffers.Enqueue(new WeakReference(copy)); return copy; }
                public byte[] CaptureScreen(RectangleF area) => CaptureScreen();
                public void Dispose() { if (_disposed) return; _disposed = true; Interlocked.Increment(ref _owner.Disposed); Interlocked.Decrement(ref _owner.Active); }
            }
        }
        private sealed class LocalFactory : TranslatorFactory
        {
            internal LocalFactory(LanguageService languages, ILogger<TranslatorFactory> logger) : base(languages, logger) { }
            public override ITranslator CreateTranslator(TranslationConfiguration configuration) => new LocalTranslator();
        }
        private sealed class LocalTranslator : ITranslator, IBatchTranslator
        {
            public Task<string> TranslateTextAsync(string text) => Task.FromResult("截图资源检查：" + text);
            public Task<IReadOnlyList<string>> TranslateLinesAsync(IReadOnlyList<string> lines, CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<string>>(lines.Select(line => "截图资源检查：" + line).ToArray());
        }
        private sealed class MemoryChat : IChatTextMediator
        {
            internal string LastError;
            public void SendText(string text, bool successful) { if (!successful) LastError = text; }
            public void SendText(string text, TextTypes type) { }
            public void SendText(string source, string translated) { }
            public void ClearTexts() { }
        }
        private sealed class MemoryRenderer : IOverlayRenderer
        {
            private readonly Canvas _canvas;
            private readonly int _width, _height;
            internal int PatchRenders;
            internal int ChildCount => _canvas.Children.Count;
            internal MemoryRenderer(int width, int height) { _width = width; _height = height; _canvas = new Canvas { Width = width, Height = height }; }
            public void BeginSnapshot(RectangleF area, Action invalidate, Func<bool> isCurrent, IntPtr sourceWindow = default) { }
            public void Render(IEnumerable<OverlayBlock> blocks, Func<bool> isCurrent) => Application.Current.Dispatcher.Invoke(() =>
            {
                if (!isCurrent()) return;
                _canvas.Children.Clear();
                var array = blocks.ToArray();
                foreach (var block in array)
                {
                    var cover = block.CoverRect;
                    var element = new Rectangle { Width = cover.Width, Height = cover.Height, Fill = OverlayTextLayout.BackgroundBrush(block) };
                    Canvas.SetLeft(element, cover.X); Canvas.SetTop(element, cover.Y); _canvas.Children.Add(element);
                    if (block.BackgroundPatch is { Length: > 0 }) PatchRenders++;
                }
                var layouts = OverlayTextLayout.MeasureBatch(array, 1, 1, 1);
                for (int index = 0; index < array.Length; index++)
                {
                    var element = OverlayTextLayout.CreateElement(layouts[index]);
                    Canvas.SetLeft(element, array[index].ScreenRect.X); Canvas.SetTop(element, array[index].ScreenRect.Y); _canvas.Children.Add(element);
                }
                _canvas.Measure(new System.Windows.Size(_width, _height)); _canvas.Arrange(new Rect(0, 0, _width, _height));
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(_width, _height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(_canvas);
            });
            public void Clear(Func<bool> isCurrent = null) => Application.Current.Dispatcher.Invoke(() => { if (isCurrent == null || isCurrent()) _canvas.Children.Clear(); });
        }
    }
}
