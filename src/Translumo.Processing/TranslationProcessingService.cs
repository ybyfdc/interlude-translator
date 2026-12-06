using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Translumo.Infrastructure;
using Translumo.OCR;
using Translumo.OCR.Configuration;
using Translumo.Processing.Configuration;
using Translumo.Processing.Interfaces;
using Translumo.Processing.Overlay;
using Translumo.Processing.TextProcessing;
using Translumo.Translation;
using Translumo.Translation.Configuration;
using Translumo.TTS;

namespace Translumo.Processing
{
    public class TranslationProcessingService : IProcessingService, IDisposable
    {
        private readonly ICapturerFactory _capturerFactory;
        private readonly IChatTextMediator _chat;
        private readonly OcrEnginesFactory _enginesFactory;
        private readonly TranslatorFactory _translatorFactory;
        private readonly TextDetectionProvider _textProvider;
        private readonly IOverlayRenderer _overlay;
        private readonly ILogger _logger;
        private readonly TranslationConfiguration _translationConfiguration;
        private readonly OcrGeneralConfiguration _ocrConfiguration;
        private readonly SemaphoreSlim _ocrGate = new(1, 1);
        private volatile SnapshotSession _session;
        private volatile bool _disposed;
        private bool _providerInitialized;
        private readonly ConcurrentDictionary<string, string> _translationCache = new(StringComparer.Ordinal);
        private long _cacheEpoch;
        public event Action<SnapshotState> StateChanged;

        private void ReportState(SnapshotSession session, SnapshotState state, bool requireActive = true)
        {
            void Report()
            {
                if (ReferenceEquals(_session, session) && (!requireActive || session == null || IsCurrent(session)))
                {
                    _logger.LogInformation("Snapshot state: {State}", state);
                    StateChanged?.Invoke(state);
                }
            }
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher == null) Report();
            else if (!dispatcher.HasShutdownStarted) dispatcher.Invoke(Report);
        }

        public bool IsStarted => _session != null && !_session.Token.IsCancellationRequested;

        // Keep constructor compatibility with the existing application services.
        public TranslationProcessingService(ICapturerFactory capturerFactory, IChatTextMediator chatTextMediator,
            OcrEnginesFactory ocrEnginesFactory, TranslatorFactory translationFactory,
            TtsFactory ttsFactory, TtsConfiguration ttsConfiguration, TextDetectionProvider textProvider,
            TranslationConfiguration translationConfiguration, OcrGeneralConfiguration ocrConfiguration,
            TextResultCacheService textResultCacheService, TextProcessingConfiguration textConfiguration,
            IOverlayRenderer overlayRenderer, ILogger<TranslationProcessingService> logger)
        {
            _capturerFactory = capturerFactory;
            _chat = chatTextMediator;
            _enginesFactory = ocrEnginesFactory;
            _translatorFactory = translationFactory;
            _textProvider = textProvider;
            _translationConfiguration = translationConfiguration;
            _ocrConfiguration = ocrConfiguration;
            _overlay = overlayRenderer;
            _logger = logger;
            _translationConfiguration.PropertyChanged += OnConfigurationChanged;
            _ocrConfiguration.PropertyChanged += OnConfigurationChanged;
        }

        // This edition has no automatic OCR/translation loop.
        public void StartProcessing() => _chat.SendText("请使用截图翻译快捷键框选区域。", TextTypes.Info);

        public void ProcessOnce(RectangleF captureArea, IntPtr sourceWindow = default)
        {
            if (_disposed) return;
            StopProcessing();
            if (captureArea.Width < 4 || captureArea.Height < 4)
            {
                _chat.SendText("框选区域太小，请重新截图。", false);
                return;
            }
            var session = new SnapshotSession();
            _session = session;
            ReportState(session, SnapshotState.Recognizing);
            _ = Task.Run(() => RunSnapshotAsync(captureArea, session, sourceWindow));
        }

        public void StopProcessing()
        {
            var old = _session;
            _session = null;
            old?.Cancel();
            _overlay.Clear(() => _session == null);
            ReportState(null, SnapshotState.Idle);
        }

        private bool IsCurrent(SnapshotSession session) =>
            ReferenceEquals(_session, session) && !session.Token.IsCancellationRequested && !_disposed;

        private void Invalidate(SnapshotSession session, string reason = "源窗口滚动、移动或切换", bool failed = false)
        {
            if (!session.TryCancel()) return;
            _logger.LogInformation("Snapshot ended: {Reason}", reason);
            // Both the condition and clear execute on the UI thread: an old watcher cannot clear a new overlay.
            _overlay.Clear(() => ReferenceEquals(_session, session));
            if (failed) _chat.SendText(reason, false);
            ReportState(session, failed ? SnapshotState.Failed : SnapshotState.Withdrawn, false);
        }

        private async Task RunSnapshotAsync(RectangleF area, SnapshotSession session, IntPtr sourceWindow)
        {
            var timer = Stopwatch.StartNew();
            try
            {
                // Allow the selection window to disappear before reading desktop pixels.
                await Task.Delay(150, session.Token).ConfigureAwait(false);
                _overlay.BeginSnapshot(area, () => Invalidate(session), () => IsCurrent(session), sourceWindow);
                session.Token.ThrowIfCancellationRequested();
                // Keep only the small session/monitor alive while the overlay is
                // visible, not the completed OCR/translation state's image data.
                await CaptureAndTranslateAsync(area, session, timer).ConfigureAwait(false);
                session.Token.ThrowIfCancellationRequested();
                ReportState(session, SnapshotState.Showing);
                await Task.Delay(Timeout.Infinite, session.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (IsCurrent(session))
                {
                    _logger.LogError(ex, "Snapshot translation failed");
                    Invalidate(session, "截图翻译失败：" + ex.Message, true);
                }
            }
            finally
            {
                Invalidate(session, "本次任务结束");
                session.Dispose();
            }
        }

        private async Task CaptureAndTranslateAsync(RectangleF area, SnapshotSession session, Stopwatch timer)
        {
            byte[] screenshot;
            using (var capturer = _capturerFactory.CreateCapturer(true)
                ?? throw new InvalidOperationException("无法初始化屏幕截图。"))
            {
                screenshot = await CaptureStableAsync(capturer, area, session.Token).ConfigureAwait(false);
            }
            // Native scroll/navigation input controls withdrawal. Hover pixels never invalidate a snapshot.

            OcrTextLine[] detectedLines;
            ITranslator translator;
            await _ocrGate.WaitAsync(session.Token).ConfigureAwait(false);
            try
            {
                session.Token.ThrowIfCancellationRequested();
                if (!_providerInitialized || _textProvider.Language != _translationConfiguration.TranslateFromLang)
                {
                    _textProvider.Language = _translationConfiguration.TranslateFromLang;
                    _providerInitialized = true;
                }
                var engines = _enginesFactory.GetEngines(_ocrConfiguration.OcrConfigurations,
                    _translationConfiguration.TranslateFromLang).ToArray();
                if (engines.Length == 0) throw new InvalidOperationException("请先启用 Windows OCR 识别引擎。");
                translator = _translatorFactory.CreateTranslator(_translationConfiguration);
                var results = new List<TextDetectionResult>();
                foreach (var engine in engines)
                {
                    session.Token.ThrowIfCancellationRequested();
                    try { results.Add(await _textProvider.GetTextAsync(engine, screenshot).ConfigureAwait(false)); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    { _logger.LogWarning("OCR engine unavailable: {Engine}, {ErrorType}", engine.GetType().Name, ex.GetType().Name); }
                }
                var ranked = results.Where(result => result?.Lines?.Any(line => line != null && !line.BoundingRect.IsEmpty) == true)
                    .OrderByDescending(result => result).ToArray();
                // An enhancement may improve body text while erasing dim links
                // and small timestamps. Keep independent regions from every pass.
                detectedLines = OcrResultCombiner.Combine(ranked.Select(result => result.Lines));
                if (ranked.Length > 0)
                    _logger.LogInformation("OCR merge: primary engine {Engine}, primary regions {PrimaryCount}, combined regions {CombinedCount}",
                        ranked[0].SourceEngine?.GetType().Name, ranked[0].Lines.Length, detectedLines.Length);
            }
            finally { _ocrGate.Release(); }
            session.Token.ThrowIfCancellationRequested();
            if (detectedLines.Length == 0) throw new InvalidOperationException("没有识别到可定位的文字。请检查源语言和 Windows OCR 设置。");
            _logger.LogInformation("OCR located {LineCount} lines", detectedLines.Length);
            _logger.LogInformation("OCR finished in {ElapsedMs} ms", timer.ElapsedMilliseconds);
            ReportState(session, SnapshotState.Translating);

            var lines = TextRegionBuilder.Build(screenshot, detectedLines.Where(line => !string.IsNullOrWhiteSpace(line.Text)
                && line.BoundingRect.Width > 0 && line.BoundingRect.Height > 0).ToArray(),
                _translationConfiguration.TranslateFromLang is Translumo.Infrastructure.Language.Languages.Chinese or Translumo.Infrastructure.Language.Languages.Japanese);
            // Background reconstruction is the last consumer of the original
            // screenshot. Network waits must not retain its full pixel buffer.
            screenshot = null;
            detectedLines = null;
            if (lines.Length == 0) throw new InvalidOperationException("没有识别到可以覆盖的文字。");
            var textPlacements = BuildTextPlacements(lines);
            var cachePrefix = $"{Interlocked.Read(ref _cacheEpoch)}:{_translationConfiguration.Translator}:{_translationConfiguration.TranslateFromLang}:{_translationConfiguration.TranslateToLang}:";
            var translated = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
            var texts = lines.Select(line => line.Text).Distinct(StringComparer.Ordinal).ToArray();
            foreach (var text in texts)
                if (_translationCache.TryGetValue(cachePrefix + text, out var cached)) translated[text] = cached;
            var pending = texts.Where(text => !translated.ContainsKey(text)).ToArray();
            var renderGate = new object();
            bool firstRender = true;
            void Publish()
            {
                lock (renderGate)
                {
                    session.Token.ThrowIfCancellationRequested();
                    var blocks = new List<OverlayBlock>();
                    foreach (var line in lines)
                    {
                        if (!translated.TryGetValue(line.Text, out var translation)) continue;
                        var captureBounds = new RectangleF(0, 0, area.Width, area.Height);
                        // OCR glyph bounds can miss a one-pixel antialiased edge.
                        // Erase that edge too, without filling the entire control.
                        var coverRect = (RectangleF)Rectangle.Ceiling(RectangleF.Intersect(RectangleF.Inflate(line.BoundingRect, 1, 1), captureBounds));
                        var placement = textPlacements[line];
                        var layoutRect = placement.Area;
                        var rect = RectangleF.Intersect(layoutRect, captureBounds);
                        if (coverRect.Width <= 0 || coverRect.Height <= 0 || rect.Width <= 0 || rect.Height <= 0) continue;
                        var bg = line.BackgroundColor;
                        var bright = bg.R * .299 + bg.G * .587 + bg.B * .114 > 128;
                        blocks.Add(new OverlayBlock
                        {
                            ScreenRect = new RectangleF(area.X + rect.X, area.Y + rect.Y, rect.Width, rect.Height),
                            CoverRect = new RectangleF(area.X + coverRect.X, area.Y + coverRect.Y, coverRect.Width, coverRect.Height),
                            SourceTextHeight = placement.SourceHeight,
                            SourceText = line.Text,
                            SourceLineCount = line.SourceLineCount,
                            RightToLeft = _translationConfiguration.TranslateToLang is Translumo.Infrastructure.Language.Languages.Arabic or Translumo.Infrastructure.Language.Languages.Persian,
                            IsCompact = line.IsCompact,
                            Translation = CompactLabelTranslation(line, translation),
                            Background = System.Windows.Media.Color.FromRgb(bg.R, bg.G, bg.B),
                            BackgroundPatch = line.BackgroundPatch,
                            TextColor = line.IsLink ? System.Windows.Media.Color.FromRgb(64, 150, 255)
                                : !line.ForegroundColor.IsEmpty && Math.Abs(Translumo.OCR.WindowsOCR.TextSurfaceAnalyzer.Brightness(line.ForegroundColor)
                                    - Translumo.OCR.WindowsOCR.TextSurfaceAnalyzer.Brightness(bg)) > 70
                                    ? System.Windows.Media.Color.FromRgb(line.ForegroundColor.R, line.ForegroundColor.G, line.ForegroundColor.B)
                                : bright ? System.Windows.Media.Color.FromRgb(20, 20, 20)
                                : System.Windows.Media.Color.FromRgb(235, 235, 235)
                        });
                    }
                    if (blocks.Count == 0) return;
                    _overlay.Render(blocks.ToArray(), () => IsCurrent(session));
                    if (firstRender) { firstRender = false; _logger.LogInformation("First translations rendered at {ElapsedMs} ms", timer.ElapsedMilliseconds); }
                    _chat.SendText($"已显示 {blocks.Count} / {lines.Length} 行译文。", TextTypes.Info);
                }
            }
            if (translated.Count > 0) Publish();
            var groups = pending.Chunk(translator is IBatchTranslator ? 8 : 1).ToArray();
            var concurrency = translator is IBatchTranslator ? 2 : 1;
            _logger.LogInformation("Translation plan: {Lines} unique lines, {CacheHits} cached, {Requests} requests, maximum concurrency {Concurrency}", texts.Length, translated.Count, groups.Length, concurrency);
            using var requestGate = new SemaphoreSlim(concurrency, concurrency);
            async Task TranslateGroupAsync(string[] group)
            {
                await requestGate.WaitAsync(session.Token).ConfigureAwait(false);
                try
                {
                    session.Token.ThrowIfCancellationRequested();
                    IReadOnlyList<string> result = translator is IBatchTranslator batch
                        ? await batch.TranslateLinesAsync(group, session.Token).ConfigureAwait(false)
                        : new[] { await translator.TranslateTextAsync(group[0]).ConfigureAwait(false) };
                    session.Token.ThrowIfCancellationRequested();
                    if (result.Count != group.Length || result.Any(string.IsNullOrWhiteSpace))
                        throw new InvalidOperationException("翻译服务返回的行数或格式不正确，请重新截图。");
                    for (int index = 0; index < group.Length; index++)
                    {
                        translated[group[index]] = result[index];
                        if (_translationCache.Count < 4096) _translationCache[cachePrefix + group[index]] = result[index];
                    }
                    Publish();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (IsCurrent(session)) Invalidate(session, "截图翻译失败：" + ex.Message, true);
                    throw;
                }
                finally { requestGate.Release(); }
            }
            await Task.WhenAll(groups.Select(TranslateGroupAsync)).ConfigureAwait(false);
            session.Token.ThrowIfCancellationRequested();
            _logger.LogInformation("Snapshot translation complete in {ElapsedMs} ms", timer.ElapsedMilliseconds);
        }

        private string CompactLabelTranslation(OcrTextLine line, string translation)
        {
            // Tiny advertising badges use standard localized UI abbreviations;
            // a full prose translation such as "Advertisement" is unreadable here.
            if (_translationConfiguration.TranslateFromLang != Translumo.Infrastructure.Language.Languages.Chinese
                || line.Text.Trim() is not ("广告" or "廣告") || line.SourceLineCount != 1
                || line.BoundingRect.Width > Math.Max(1, line.SourceTextHeight) * 4) return translation;
            return _translationConfiguration.TranslateToLang switch
            {
                Translumo.Infrastructure.Language.Languages.English => "Ad",
                Translumo.Infrastructure.Language.Languages.Russian => "Рекл.",
                Translumo.Infrastructure.Language.Languages.Japanese => "広告",
                Translumo.Infrastructure.Language.Languages.Korean => "광고",
                Translumo.Infrastructure.Language.Languages.French => "Pub.",
                Translumo.Infrastructure.Language.Languages.German => "Werb.",
                Translumo.Infrastructure.Language.Languages.Arabic => "إعلان",
                Translumo.Infrastructure.Language.Languages.Thai => "โฆษณา",
                _ => translation
            };
        }

        private static Dictionary<OcrTextLine, (RectangleF Area, float SourceHeight)> BuildTextPlacements(OcrTextLine[] lines)
        {
            var result = new Dictionary<OcrTextLine, (RectangleF Area, float SourceHeight)>();
            foreach (var line in lines)
            {
                var bounds = line.BoundingRect;
                // OCR's glyph bounds vary with ascenders/descenders: "Ask" is shorter
                // than "repositories" even when their actual UI font is the same.
                var row = lines.Where(other =>
                {
                    var candidate = other.BoundingRect;
                    var overlap = Math.Min(bounds.Bottom, candidate.Bottom) - Math.Max(bounds.Top, candidate.Top);
                    return candidate.Height <= bounds.Height * 1.5f && candidate.Height >= bounds.Height / 1.5f
                        && overlap > Math.Min(bounds.Height, candidate.Height) * .5f
                        && Math.Abs(bounds.Top + bounds.Height / 2 - candidate.Top - candidate.Height / 2)
                            < Math.Max(bounds.Height, candidate.Height) * .5f;
                }).ToArray();
                var rowTop = row.Min(other => other.BoundingRect.Top);
                var rowBottom = row.Max(other => other.BoundingRect.Bottom);
                var area = line.LayoutRect is { Width: > 0, Height: > 0 } available ? available
                    : RectangleF.FromLTRB(bounds.Left, rowTop, bounds.Right, rowBottom);
                var heights = row.Select(other => other.SourceTextHeight > 0 ? other.SourceTextHeight : other.BoundingRect.Height).OrderBy(h => h).ToArray();
                bool iconOutlier = row.Max(other => other.BoundingRect.Height) <= row.Min(other => other.BoundingRect.Height) * 1.15f
                    && heights[^1] > heights[0] * 1.25f;
                result[line] = (area, iconOutlier ? heights[(heights.Length - 1) / 2] : heights[^1]);
            }

            // Separate OCR engines may each find only one row in the same control.
            // Their individual layouts then both claim its full height. Reconcile
            // only overlapping safe areas after merging, using the original glyph
            // gap so that a translation never consumes another source row's space.
            var originalAreas = result.ToDictionary(entry => entry.Key, entry => entry.Value.Area);
            foreach (var upper in lines)
            {
                if (upper.LayoutRect is not { Width: > 0, Height: > 0 }) continue;
                foreach (var lower in lines)
                {
                    if (lower.LayoutRect is not { Width: > 0, Height: > 0 }
                        || upper.BoundingRect.Bottom >= lower.BoundingRect.Top) continue;
                    var upperOriginal = originalAreas[upper];
                    var lowerOriginal = originalAreas[lower];
                    var horizontalOverlap = Math.Min(upperOriginal.Right, lowerOriginal.Right)
                        - Math.Max(upperOriginal.Left, lowerOriginal.Left);
                    var verticalOverlap = Math.Min(upperOriginal.Bottom, lowerOriginal.Bottom)
                        - Math.Max(upperOriginal.Top, lowerOriginal.Top);
                    if (verticalOverlap <= 0
                        || horizontalOverlap <= Math.Min(upperOriginal.Width, lowerOriginal.Width) * .5f) continue;

                    var midpoint = (upper.BoundingRect.Bottom + lower.BoundingRect.Top) / 2f;
                    var upperPlacement = result[upper];
                    var lowerPlacement = result[lower];
                    var upperArea = upperPlacement.Area;
                    var lowerArea = lowerPlacement.Area;
                    result[upper] = (RectangleF.FromLTRB(upperArea.Left, upperArea.Top, upperArea.Right,
                        Math.Max(upper.BoundingRect.Bottom, Math.Min(upperArea.Bottom, midpoint))),
                        upperPlacement.SourceHeight);
                    result[lower] = (RectangleF.FromLTRB(lowerArea.Left,
                        Math.Min(lower.BoundingRect.Top, Math.Max(lowerArea.Top, midpoint)),
                        lowerArea.Right, lowerArea.Bottom), lowerPlacement.SourceHeight);
                }
            }
            return result;
        }

        private static async Task<byte[]> CaptureStableAsync(IScreenCapturer capturer, RectangleF area, CancellationToken token)
        {
            byte[] shot = capturer.CaptureScreen(area);
            var previous = BuildFingerprint(shot);
            int stableFrames = 0;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                await Task.Delay(80, token).ConfigureAwait(false);
                shot = capturer.CaptureScreen(area);
                var current = BuildFingerprint(shot);
                stableFrames = FingerprintDiff(previous, current) < .01 ? stableFrames + 1 : 0;
                if (stableFrames >= 2) return shot;
                previous = current;
            }
            throw new InvalidOperationException("选区画面尚未稳定，请停止滚动后再截图。");
        }

        public static byte[] BuildFingerprint(byte[] screenshot)
        {
            using var stream = new MemoryStream(screenshot);
            using var source = Image.FromStream(stream);
            using var small = new Bitmap(128, 72);
            using (var graphics = Graphics.FromImage(small))
            {
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                graphics.DrawImage(source, 0, 0, small.Width, small.Height);
            }
            var result = new byte[small.Width * small.Height];
            for (var y = 0; y < small.Height; y++)
                for (var x = 0; x < small.Width; x++)
                {
                    var c = small.GetPixel(x, y);
                    result[y * small.Width + x] = (byte)((c.R * 30 + c.G * 59 + c.B * 11) / 100);
                }
            // Local brightness gradients retain text geometry while tolerating uniform hover highlights.
            var edges = new byte[result.Length];
            for (var y = 0; y < small.Height - 1; y++)
                for (var x = 0; x < small.Width - 1; x++)
                {
                    var index = y * small.Width + x;
                    var strength = Math.Abs(result[index] - result[index + 1])
                        + Math.Abs(result[index] - result[index + small.Width]);
                    edges[index] = strength >= 24 ? (byte)255 : (byte)0;
                }
            return edges;
        }

        public static double FingerprintDiff(byte[] a, byte[] b)
        {
            if (a.Length != b.Length || a.Length == 0) return 1;
            var changed = 0;
            for (var i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > 18) changed++;
            return (double)changed / a.Length;
        }

        private void OnConfigurationChanged(object sender, PropertyChangedEventArgs e)
        {
            Interlocked.Increment(ref _cacheEpoch);
            _translationCache.Clear();
            StopProcessing();
        }
        public void Dispose()
        {
            _disposed = true;
            StopProcessing();
            _translationConfiguration.PropertyChanged -= OnConfigurationChanged;
            _ocrConfiguration.PropertyChanged -= OnConfigurationChanged;
            // In-flight OCR owns its engine/provider until it finishes; do not dispose underneath it.
        }
    }
}
