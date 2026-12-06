using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Threading;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Translumo.Infrastructure.Language;
using Translumo.OCR.WindowsOCR;
using Translumo.Translation;
using Translumo.Translation.Configuration;
using Translumo.Processing;
using Translumo.Processing.Interfaces;
using Translumo.Processing.Overlay;
using Translumo.Processing.TextProcessing;
using Translumo.Processing.Configuration;
using Translumo.OCR;
using Translumo.OCR.Configuration;
using Translumo.TTS;
using Translumo.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Translumo.Services
{
    // Explicit local diagnostic: synthetic public English text only, never captures the desktop.
    public static class DiagnosticRunner
    {
        public static async Task RunAsync(IServiceProvider services)
        {
            var stages = new List<object>();
            var saved = services.GetRequiredService<TranslationConfiguration>();
            byte[] sample = null;
            var sampleArea = new RectangleF(0, 0, 1000, 240);
            var args = Environment.GetCommandLineArgs();
            string Option(string name) { int at = Array.IndexOf(args, name); return at >= 0 && at + 1 < args.Length ? args[at + 1] : null; }
            Languages LanguageOption(string name, Languages fallback) => Enum.TryParse<Languages>(Option(name), true, out var value) && Enum.IsDefined(value) ? value : fallback;
            var fromLanguage = LanguageOption("--diagnose-from", Languages.English);
            var toLanguage = LanguageOption("--diagnose-to", Languages.Chinese);
            var outputDirectory = Option("--diagnose-output") ?? AppContext.BaseDirectory;
            Directory.CreateDirectory(outputDirectory);
            var replayArgument = Array.IndexOf(args, "--diagnose-replay-translations");
            IReadOnlyDictionary<string, string> recorded = replayArgument >= 0 && replayArgument + 1 < args.Length
                ? OverlayReplayRunner.ReadTranslations(args[replayArgument + 1]) : null;
            TranslatorFactory factory = recorded == null ? services.GetRequiredService<TranslatorFactory>()
                : new ReplayTranslatorFactory(services.GetRequiredService<LanguageService>(), services.GetRequiredService<ILogger<TranslatorFactory>>(), recorded);
            var imageArgument = Array.IndexOf(args, "--diagnose-image");
            bool suppliedImage = imageArgument >= 0 && imageArgument + 1 < args.Length;
            try
            {
                using var bitmap = new Bitmap(1000, 240);
                using (var graphics = Graphics.FromImage(bitmap))
                using (var font = new Font("Arial", 26))
                {
                    graphics.Clear(Color.White);
                    graphics.DrawString("Welcome to GitHub", font, Brushes.Black, 30, 30);
                    graphics.DrawString("Latest from our changelog", font, Brushes.Black, 30, 110);
                }
                using var imageStream = new MemoryStream();
                bitmap.Save(imageStream, ImageFormat.Png);
                sample = suppliedImage ? await File.ReadAllBytesAsync(args[imageArgument + 1]) : imageStream.ToArray();
                using (var dimensions = new MemoryStream(sample))
                using (var sourceImage = Image.FromStream(dimensions)) sampleArea = new RectangleF(0, 0, sourceImage.Width, sourceImage.Height);
                var engine = new WindowsOCREngine(services.GetRequiredService<LanguageService>().GetLanguageDescriptor(fromLanguage));
                var lines = await Task.Run(() => engine.GetTextLinesWithRects(sample));
                stages.Add(new { Stage = suppliedImage ? "Windows OCR (user-provided test image)" : "Windows OCR (synthetic English)", Success = lines.Length >= 2 && lines.All(l => !l.BoundingRect.IsEmpty), LineCount = lines.Length,
                    Regions = lines.Select(line => new { line.Text, line.BoundingRect, line.LayoutRect, line.IsCompact }).ToArray() });
            }
            catch (Exception ex) { stages.Add(new { Stage = "Windows OCR (synthetic English)", Success = false, Error = Clean(ex.Message, saved) }); }
            try
            {
                var test = new TranslationConfiguration
                {
                    Translator = saved.Translator, TranslateFromLang = fromLanguage, TranslateToLang = toLanguage,
                    LlmApiKey = saved.LlmApiKey, DeeplApiKey = saved.DeeplApiKey, YandexApiKey = saved.YandexApiKey,
                    OpenAiApiKey = saved.OpenAiApiKey, OpenAiModel = saved.OpenAiModel
                };
                if (recorded == null)
                {
                    var result = await factory.CreateTranslator(test).TranslateTextAsync(fromLanguage == Languages.Chinese ? "欢迎使用截图翻译。" : "Welcome to GitHub.");
                    stages.Add(new { Stage = "Configured translation provider", Provider = test.Translator.ToString(), Success = !string.IsNullOrWhiteSpace(result), PublicTestTranslation = result });
                }
                else stages.Add(new { Stage = "Recorded translations (offline; no API)", Success = recorded.Count > 0 });
            }
            catch (Exception ex) { stages.Add(new { Stage = "Configured translation provider", Provider = saved.Translator.ToString(), Success = false, Error = Clean(ex.Message, saved) }); }
            if (sample != null)
            {
                var chat = new DiagnosticChat();
                var renderer = new DiagnosticRenderer();
                var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var states = new List<string>();
                var testConfig = new TranslationConfiguration
                {
                    Translator = saved.Translator, TranslateFromLang = fromLanguage, TranslateToLang = toLanguage,
                    LlmApiKey = saved.LlmApiKey, DeeplApiKey = saved.DeeplApiKey, YandexApiKey = saved.YandexApiKey,
                    OpenAiApiKey = saved.OpenAiApiKey, OpenAiModel = saved.OpenAiModel
                };
                TranslationProcessingService processing = null;
                try
                {
                    processing = new TranslationProcessingService(new DiagnosticCapture(sample), chat,
                        services.GetRequiredService<OcrEnginesFactory>(), factory,
                        services.GetRequiredService<TtsFactory>(), services.GetRequiredService<TtsConfiguration>(),
                        services.GetRequiredService<TextDetectionProvider>(), testConfig, services.GetRequiredService<OcrGeneralConfiguration>(),
                        services.GetRequiredService<TextResultCacheService>(), services.GetRequiredService<TextProcessingConfiguration>(),
                        renderer, services.GetRequiredService<ILogger<TranslationProcessingService>>());
                    processing.StateChanged += state =>
                    {
                        states.Add(state.ToString());
                        if (state == SnapshotState.Showing) completed.TrySetResult(true);
                        if (state == SnapshotState.Failed) completed.TrySetResult(false);
                    };
                    var timer = Stopwatch.StartNew();
                    processing.ProcessOnce(sampleArea);
                    var success = await completed.Task.WaitAsync(TimeSpan.FromSeconds(75));
                    var finalBlocks = renderer.LastBlocks;
                    if (success && suppliedImage)
                    {
                        var previewPath = Path.Combine(outputDirectory, "diagnostic-overlay.png");
                        var layouts = await System.Windows.Application.Current.Dispatcher.InvokeAsync(() => OverlayPreviewRenderer.WritePng(sample, finalBlocks, previewPath));
                        stages.Add(new { Stage = "Production overlay layout export", Success = File.Exists(previewPath) && layouts.All(layout =>
                                layout.TextWidth <= layout.AvailableWidth + .01 && layout.TextHeight <= layout.AvailableHeight + .01), Image = Path.GetFileName(previewPath), Layouts = layouts,
                            Blocks = finalBlocks.Select(block => new { block.SourceText, block.Translation, block.ScreenRect, block.CoverRect, block.SourceTextHeight, block.SourceLineCount, block.IsCompact, block.RightToLeft, block.BackgroundPatch,
                                Background = block.Background.ToString(), TextColor = block.TextColor.ToString() }).ToArray() });
                    }
                    stages.Add(new { Stage = suppliedImage ? "Production pipeline (user-provided test image, recorded renderer)" : "Production pipeline (synthetic image, recorded renderer)", Success = success && renderer.BlockCount >= 2,
                        ElapsedMs = timer.ElapsedMilliseconds,
                        RenderedLines = renderer.BlockCount, RenderCalls = renderer.Calls, States = states.ToArray(), Error = Clean(chat.LastError ?? string.Empty, saved) });
                    processing.StopProcessing();
                    completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    timer.Restart();
                    processing.ProcessOnce(sampleArea);
                    var cachedSuccess = await completed.Task.WaitAsync(TimeSpan.FromSeconds(75));
                    stages.Add(new { Stage = "Repeated same-image snapshot with in-memory translations", Success = cachedSuccess, ElapsedMs = timer.ElapsedMilliseconds, RenderedLines = renderer.BlockCount });
                }
                catch (Exception ex) { stages.Add(new { Stage = "Production OCR and translation orchestration", Success = false, Error = Clean(ex.Message, saved) }); }
                finally { processing?.StopProcessing(); processing?.Dispose(); }
            }
            var report = new { Timestamp = DateTimeOffset.Now, SourceLanguage = fromLanguage.ToString(), TargetLanguage = toLanguage.ToString(), Note = recorded != null ? "Offline production OCR and layout with recorded translations; no API call or desktop capture." : suppliedImage ? "User-provided public test image; extracted text sent only to configured translator. No desktop capture or keys included." : "Synthetic public text only; no desktop capture or keys included.", Stages = stages };
            await File.WriteAllTextAsync(Path.Combine(outputDirectory, "diagnostic-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        }
        private static string Clean(string value, TranslationConfiguration saved)
        {
            foreach (var key in new[] { saved.LlmApiKey, saved.DeeplApiKey, saved.YandexApiKey, saved.OpenAiApiKey })
                if (!string.IsNullOrEmpty(key)) value = value.Replace(key, "[redacted]", StringComparison.Ordinal);
            return value;
        }
        private sealed class ReplayTranslatorFactory : TranslatorFactory
        {
            private readonly IReadOnlyDictionary<string, string> _translations;
            internal ReplayTranslatorFactory(LanguageService languages, ILogger<TranslatorFactory> logger, IReadOnlyDictionary<string, string> translations)
                : base(languages, logger) => _translations = translations;
            public override ITranslator CreateTranslator(TranslationConfiguration configuration) => new ReplayTranslator(_translations);
        }
        private sealed class ReplayTranslator : ITranslator, IBatchTranslator
        {
            private readonly IReadOnlyDictionary<string, string> _translations;
            internal ReplayTranslator(IReadOnlyDictionary<string, string> translations) => _translations = translations;
            public Task<string> TranslateTextAsync(string text) => Task.FromResult(_translations[text]);
            public async Task<IReadOnlyList<string>> TranslateLinesAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
            {
                await Task.Delay(40, cancellationToken).ConfigureAwait(false);
                return texts.Select(text => _translations.TryGetValue(text, out var value) ? value
                    : throw new InvalidOperationException("The recorded report has no translation for an OCR region.")).ToArray();
            }
        }
        private sealed class DiagnosticCapture : ICapturerFactory, IScreenCapturer
        {
            private readonly byte[] _image;
            public DiagnosticCapture(byte[] image) => _image = image;
            public int CaptureAttempts { get; set; } = 1;
            public RectangleF CaptureArea => new(0, 0, 1000, 240);
            public IScreenCapturer CreateCapturer(bool reliable) => new DiagnosticCapture(_image);
            public byte[] CaptureScreen() => _image;
            public byte[] CaptureScreen(RectangleF area) => _image;
            public void Initialize() { }
            public void Dispose() { }
        }
        private sealed class DiagnosticRenderer : IOverlayRenderer
        {
            public int BlockCount, Calls;
            public OverlayBlock[] LastBlocks = Array.Empty<OverlayBlock>();
            public void BeginSnapshot(RectangleF area, Action invalidate, Func<bool> isCurrent, IntPtr sourceWindow = default) { }
            public void Render(IEnumerable<OverlayBlock> blocks, Func<bool> isCurrent)
            { if (isCurrent()) { LastBlocks = blocks.ToArray(); BlockCount = LastBlocks.Length; Calls++; } }
            public void Clear(Func<bool> isCurrent = null) { }
        }
        private sealed class DiagnosticChat : IChatTextMediator
        {
            public string LastError;
            public void SendText(string text, bool successful) { if (!successful) LastError = text; }
            public void SendText(string text, TextTypes type) { }
            public void SendText(string original, string translated) { }
            public void ClearTexts() { }
        }
    }
}
