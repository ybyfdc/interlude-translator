using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Translumo.Processing;
using Translumo.Processing.Interfaces;
using Translumo.Processing.Overlay;
using Translumo.Processing.TextProcessing;
using Translumo.Translation;
using Translumo.Translation.Configuration;
using Translumo.OCR;

static class Program
{
    private static int _passed;

    static async Task Main(string[] args)
    {
        if (args.Contains("--resource-checks"))
        {
            await ResourceChecks();
            Console.WriteLine($"{_passed} screenshot resource checks passed.");
            return;
        }
        await Run("Idle never starts automatic OCR", async h =>
        {
            h.Service.StartProcessing();
            await Task.Delay(350);
            Check(h.Provider.Count == 0);
        });
        await Run("Stable image renders without repeating OCR or pixel capture", async h =>
        {
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            var renders = h.Renderer.Renders;
            var captures = h.Capture.Captures;
            await Task.Delay(400);
            Check(h.Renderer.Visible && h.Renderer.Renders == renders && h.Provider.Count == 1);
            Check(h.Capture.Captures == captures, "Showing a translation must not start a pixel monitoring loop.");
        });
        await Run("Native wheel invalidation rejects late translation", async h =>
        {
            var late = h.DelayTranslation();
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.Translator.Calls == 1);
            h.Renderer.Invalidate();
            late.SetResult("late");
            await Task.Delay(300);
            Check(h.Renderer.Renders == 0 && !h.Renderer.Visible && h.LastState == SnapshotState.Withdrawn);
        });
        await Run("Whole-region hover pixel changes during translation do not cancel it", async h =>
        {
            var late = h.DelayTranslation();
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.Translator.Calls == 1);
            var captures = h.Capture.Captures;
            h.Capture.Image = Harness.MakeHoverScene();
            await Task.Delay(700);
            Check(h.Service.IsStarted && h.LastState == SnapshotState.Translating);
            Check(h.Capture.Captures == captures);
            late.SetResult("translation survives hover");
            await Showing(h);
            Check(h.Renderer.Blocks[0].Translation == "translation survives hover");
        });
        await Run("Hover highlight, tooltip and arbitrary pixels preserve visible translation", async h =>
        {
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            var captures = h.Capture.Captures;
            h.Capture.Image = Harness.MakeHoverScene();
            await Task.Delay(700);
            Check(h.Renderer.Visible && h.Service.IsStarted && h.LastState == SnapshotState.Showing);
            Check(h.Capture.Captures == captures);
        });
        await Run("Capture failure after rendering cannot withdraw a stable overlay", async h =>
        {
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            h.Capture.Fail = true;
            await Task.Delay(700);
            Check(h.Renderer.Visible && h.Service.IsStarted && h.LastState == SnapshotState.Showing && h.Chat.Errors == 0);
        });
        await Run("Explicit source operation withdraws an existing overlay", async h =>
        {
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            h.Renderer.Invalidate();
            await Until(() => !h.Renderer.Visible && h.LastState == SnapshotState.Withdrawn);
            Check(!h.Service.IsStarted);
        });
        await Run("Fingerprint checks remain available for initial capture stability", h =>
        {
            var original = TranslationProcessingService.BuildFingerprint(Harness.MakeScene());
            var brighter = TranslationProcessingService.BuildFingerprint(Harness.MakeScene(brightness: 30));
            var moved = TranslationProcessingService.BuildFingerprint(Harness.MakeScene(offset: 4));
            Check(TranslationProcessingService.FingerprintDiff(original, brighter) <= .025);
            Check(TranslationProcessingService.FingerprintDiff(original, moved) > .025);
            return Task.CompletedTask;
        });
        await Run("Initial capture waits for moving frames to settle before OCR", async h =>
        {
            h.Capture.Frames.Enqueue(Harness.MakeScene(offset: 4));
            h.Capture.Frames.Enqueue(Harness.MakeScene(offset: 8));
            h.Capture.Frames.Enqueue(Harness.MakeScene());
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            Check(h.Capture.Captures >= 5 && h.Provider.Count == 1);
        });
        await Run("Permanently moving initial capture fails without starting OCR", async h =>
        {
            for (var index = 0; index < 12; index++)
                h.Capture.Frames.Enqueue(Harness.MakeScene(offset: index % 2 == 0 ? 0 : 4));
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.LastState == SnapshotState.Failed);
            Check(h.Provider.Count == 0 && h.Translator.Calls == 0 && h.Renderer.Renders == 0 && h.Chat.Errors == 1);
            await Task.Delay(150);
            Check(h.LastState == SnapshotState.Failed);
        });
        await Run("First translated line renders while the second line is pending", async h =>
        {
            var second = Completion<string>();
            h.Provider.Detect = () => Task.FromResult(Harness.Detection("hello", "world"));
            h.Translator.Translate = text => text == "hello" ? Task.FromResult("first translation") : second.Task;
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.Translator.Calls == 2 && h.Renderer.Visible);
            Check(h.Renderer.Blocks.Length == 1 && h.Renderer.Blocks[0].Translation == "first translation");
            second.SetResult("second translation");
            await Until(() => h.LastState == SnapshotState.Showing && h.Renderer.Blocks.Length == 2);
            Check(h.Renderer.Blocks[1].Translation == "second translation");
        });
        await Run("Legacy ordinary translators keep requests serialized for provider safety", async h =>
        {
            var release = Completion<string>();
            h.SetLines(7);
            h.Translator.Translate = _ => release.Task;
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.Translator.Active == 1);
            await Task.Delay(150);
            Check(h.Translator.Calls == 1 && h.Translator.MaxActive == 1);
            release.SetResult("translated");
            await Showing(h);
            Check(h.Translator.Calls == 7 && h.Translator.MaxActive == 1 && h.Renderer.Blocks.Length == 7);
        });
        await Run("Repeated OCR text requests one ordinary translation for every location", async h =>
        {
            h.Provider.Detect = () => Task.FromResult(Harness.Detection("hello", "world", "hello"));
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            Check(h.Translator.Calls == 2 && h.Translator.Requests.Count(text => text == "hello") == 1);
            Check(h.Renderer.Blocks.Length == 3 && h.Renderer.Blocks.Select(block => block.ScreenRect.Y).Distinct().Count() == 3);
        });
        await Run("Neighboring control labels keep independent layout and erasure rectangles", async h =>
        {
            h.Area = new RectangleF(100, 200, 300, 72);
            h.Provider.Detect = () => Task.FromResult(new TextDetectionResult { Lines = new[] {
                new OcrTextLine { Text = "Debug", BoundingRect = new RectangleF(40, 20, 55, 20), LayoutRect = new RectangleF(37, 12, 65, 36), IsCompact = true, BackgroundColor = Color.Black },
                new OcrTextLine { Text = "Agent", BoundingRect = new RectangleF(155, 20, 50, 20), LayoutRect = new RectangleF(151, 12, 62, 36), IsCompact = true, BackgroundColor = Color.Black }
            }});
            await Task.Run(() => h.Service.ProcessOnce(h.Area));
            await Showing(h);
            var blocks = h.Renderer.Blocks;
            Check(blocks.Length == 2 && blocks[0].IsCompact && blocks[1].IsCompact);
            Check(blocks[0].CoverRect == new RectangleF(139, 219, 57, 22));
            Check(blocks[0].ScreenRect == new RectangleF(137, 212, 65, 36));
            Check(blocks[0].SourceTextHeight == 20 && blocks[0].ScreenRect.Right < blocks[1].ScreenRect.Left);
            Check(h.Translator.Requests.Contains("Debug") && h.Translator.Requests.Contains("Agent"));
        });
        await Run("Partly selected labels clip both layout and cover to the captured image", async h =>
        {
            h.Provider.Detect = () => Task.FromResult(new TextDetectionResult { Lines = new[] {
                new OcrTextLine { Text = "Create issue", BoundingRect = new RectangleF(100, 20, 70, 20), LayoutRect = new RectangleF(98, 12, 100, 36), IsCompact = true, BackgroundColor = Color.Black }
            }});
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            var block = h.Renderer.Blocks.Single();
            Check(block.CoverRect.Right == h.Area.Right && block.ScreenRect.Right == h.Area.Right);
            Check(block.CoverRect.Left >= h.Area.Left && block.ScreenRect.Top >= h.Area.Top);
        });
        await Run("Missing or empty layout falls back to the original text box", async h =>
        {
            h.Provider.Detect = () => Task.FromResult(new TextDetectionResult { Lines = new[] {
                new OcrTextLine { Text = "hello", BoundingRect = new RectangleF(5, 5, 60, 20), LayoutRect = RectangleF.Empty, BackgroundColor = Color.White }
            }});
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            var block = h.Renderer.Blocks.Single();
            Check(block.ScreenRect == new RectangleF(h.Area.X + 5, h.Area.Y + 5, 60, 20) && !block.IsCompact);
            Check(block.CoverRect.Contains(block.ScreenRect) && block.CoverRect.Width == 62);
            Check(block.SourceTextHeight == 20);
        });
        await Run("Same-row labels use a consistent source height without widening into icons", async h =>
        {
            h.Area = new RectangleF(100, 200, 300, 100);
            h.Provider.Detect = () => Task.FromResult(new TextDetectionResult { Lines = new[] {
                new OcrTextLine { Text = "Auto", BoundingRect = new RectangleF(20, 24, 44, 15), IsCompact = true, BackgroundColor = Color.Black },
                new OcrTextLine { Text = "Balanced", BoundingRect = new RectangleF(140, 23, 100, 21), IsCompact = true, BackgroundColor = Color.Black },
                new OcrTextLine { Text = "Next row", BoundingRect = new RectangleF(20, 65, 100, 20), BackgroundColor = Color.Black }
            }});
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            var first = h.Renderer.Blocks.Single(block => block.CoverRect.Left == 119 && block.CoverRect.Top == 223);
            var second = h.Renderer.Blocks.Single(block => block.CoverRect.Left == 239);
            var nextRow = h.Renderer.Blocks.Single(block => block.CoverRect.Top == 264);
            Check(first.SourceTextHeight == 21 && second.SourceTextHeight == 21);
            Check(first.ScreenRect == new RectangleF(120, 223, 44, 21));
            Check(first.CoverRect == new RectangleF(119, 223, 46, 17));
            Check(first.ScreenRect.Bottom < nextRow.ScreenRect.Top);
        });
        await Run("Different-size neighboring text does not inflate a small badge", async h =>
        {
            h.Area = new RectangleF(100, 200, 300, 100);
            h.Provider.Detect = () => Task.FromResult(new TextDetectionResult { Lines = new[] {
                new OcrTextLine { Text = "tiny", BoundingRect = new RectangleF(10, 30, 30, 10), BackgroundColor = Color.Black },
                new OcrTextLine { Text = "Heading", BoundingRect = new RectangleF(100, 10, 150, 40), BackgroundColor = Color.Black }
            }});
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            var badge = h.Renderer.Blocks.Single(block => block.CoverRect.Left == 109);
            var heading = h.Renderer.Blocks.Single(block => block.CoverRect.Left == 199);
            Check(badge.SourceTextHeight == 10 && badge.ScreenRect.Height == 10);
            Check(heading.SourceTextHeight == 40);
        });
        await Run("Thirteen unique lines use two batch requests of at most eight", async h =>
        {
            var batch = h.UseBatchTranslator();
            h.SetLines(13);
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            Check(batch.Calls == 2 && batch.SingleCalls == 0 && batch.Requests.Sum(lines => lines.Length) == 13);
            Check(batch.Requests.All(lines => lines.Length <= 8) && h.Renderer.Blocks.Length == 13);
        });
        await Run("Batch translators run at most two batches concurrently", async h =>
        {
            var release = Completion<bool>();
            var batch = h.UseBatchTranslator();
            batch.Translate = async (lines, _) => { await release.Task; return lines.Select(text => "translated:" + text).ToArray(); };
            h.SetLines(25);
            h.Service.ProcessOnce(h.Area);
            await Until(() => batch.Active == 2);
            await Task.Delay(150);
            Check(batch.Calls == 2 && batch.MaxActive == 2);
            release.SetResult(true);
            await Showing(h);
            Check(batch.Calls == 4 && batch.MaxActive == 2 && h.Renderer.Blocks.Length == 25);
        });
        await Run("Completed second batch renders while the first batch remains pending", async h =>
        {
            var first = Completion<IReadOnlyList<string>>();
            var second = Completion<IReadOnlyList<string>>();
            var batch = h.UseBatchTranslator();
            batch.Translate = (lines, _) => lines[0] == "line 0" ? first.Task : second.Task;
            h.SetLines(13);
            h.Service.ProcessOnce(h.Area);
            await Until(() => batch.Calls == 2);
            second.SetResult(Enumerable.Range(8, 5).Select(index => "translated:line " + index).ToArray());
            await Until(() => h.Renderer.Visible && h.Renderer.Blocks.Length == 5);
            Check(h.LastState == SnapshotState.Translating && h.Renderer.Blocks.All(block => block.ScreenRect.Y >= h.Area.Y + 205));
            first.SetResult(Enumerable.Range(0, 8).Select(index => "translated:line " + index).ToArray());
            await Showing(h);
            Check(h.Renderer.Blocks.Length == 13);
            foreach (var block in h.Renderer.Blocks)
            {
                var index = (int)((block.ScreenRect.Y - h.Area.Y - 5) / 25);
                Check(block.Translation == "translated:line " + index, "Out-of-order completion must preserve each translation's position.");
            }
        });
        await Run("Repeated OCR text requests one batch item for every location", async h =>
        {
            var batch = h.UseBatchTranslator();
            h.Provider.Detect = () => Task.FromResult(Harness.Detection("hello", "world", "hello"));
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            Check(batch.Calls == 1 && batch.Requests.Single().Length == 2 && h.Renderer.Blocks.Length == 3);
            Check(batch.Requests.Single().Distinct().Count() == 2);
        });
        await Run("Explicit cancellation rejects every late batch result", async h =>
        {
            var late = Completion<IReadOnlyList<string>>();
            var batch = h.UseBatchTranslator();
            batch.Translate = (_, _) => late.Task;
            h.SetLines(13);
            h.Service.ProcessOnce(h.Area);
            await Until(() => batch.Calls == 2);
            h.Renderer.Invalidate();
            late.SetResult(Enumerable.Repeat("late", 8).ToArray());
            await Task.Delay(300);
            Check(h.Renderer.Renders == 0 && !h.Renderer.Visible && h.LastState == SnapshotState.Withdrawn);
        });
        await Run("Repeated screenshots reuse ordinary translations across positions", async h =>
        {
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            Check(h.Translator.Calls == 1);
            h.Service.ProcessOnce(new RectangleF(300, 200, 128, 72));
            await Showing(h);
            Check(h.Translator.Calls == 1 && h.Provider.Count == 2 && h.Renderer.Blocks[0].ScreenRect.X == 305);
        });
        await Run("Repeated screenshots reuse batch translation cache", async h =>
        {
            var batch = h.UseBatchTranslator();
            h.SetLines(13);
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            Check(batch.Calls == 2);
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            Check(batch.Calls == 2 && h.Provider.Count == 2 && h.Renderer.Blocks.Length == 13);
        });
        await Run("Cached lines render immediately while only new lines are requested", async h =>
        {
            var batch = h.UseBatchTranslator();
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            var pending = Completion<IReadOnlyList<string>>();
            batch.Translate = (_, _) => pending.Task;
            h.Provider.Detect = () => Task.FromResult(Harness.Detection("hello", "new text"));
            h.Service.ProcessOnce(h.Area);
            await Until(() => batch.Calls == 2 && h.Renderer.Visible);
            Check(h.LastState == SnapshotState.Translating && h.Renderer.Blocks.Length == 1);
            Check(batch.Requests.Last().SequenceEqual(new[] { "new text" }));
            pending.SetResult(new[] { "new translation" });
            await Showing(h);
            Check(h.Renderer.Blocks.Length == 2 && h.Renderer.Blocks[1].Translation == "new translation");
        });
        await Run("Language, provider and credential changes clear the memory cache", async h =>
        {
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            var changes = new Action[]
            {
                () => h.Configuration.TranslateFromLang = Translumo.Infrastructure.Language.Languages.Russian,
                () => h.Configuration.TranslateToLang = Translumo.Infrastructure.Language.Languages.Chinese,
                () => h.Configuration.Translator = 3,
                () => h.Configuration.LlmApiKey = "offline-test-placeholder"
            };
            for (var index = 0; index < changes.Length; index++)
            {
                changes[index]();
                Check(!h.Renderer.Visible && !h.Service.IsStarted);
                h.Service.ProcessOnce(h.Area);
                await Showing(h);
                Check(h.Translator.Calls == index + 2, "Configuration changes must invalidate cached translations.");
            }
        });
        await Run("Optional enhanced OCR failure retains a successful ordinary result", async h =>
        {
            h.Engines.Engines = new object[] { new OrdinaryOcr(), new UnsupportedEnhancedOcr() };
            h.Provider.DetectEngine = engine => engine is UnsupportedEnhancedOcr
                ? Task.FromException<TextDetectionResult>(new NotSupportedException("optional enhancement unavailable"))
                : Task.FromResult(Harness.Detection());
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            Check(h.Provider.Count == 2 && h.Translator.Calls == 1 && h.Chat.Errors == 0);
        });
        await Run("Higher-scored enhancement cannot discard a gray footer from ordinary OCR", async h =>
        {
            using (var bitmap = new Bitmap(128, 72))
            using (var graphics = Graphics.FromImage(bitmap))
            using (var bytes = new MemoryStream())
            {
                graphics.Clear(Color.FromArgb(13, 17, 23));
                bitmap.Save(bytes, ImageFormat.Png);
                h.Capture.Image = bytes.ToArray();
            }
            var primary = new TextDetectionResult { Score = 10, Lines = new[] {
                new OcrTextLine { Text = "Latest changes", BoundingRect = new RectangleF(5, 5, 100, 20), BackgroundColor = Color.White }
            }};
            var ordinary = new TextDetectionResult { Score = 1, Lines = new[] {
                new OcrTextLine { Text = "Noisy body text", BoundingRect = new RectangleF(6, 5, 100, 20), BackgroundColor = Color.Black },
                new OcrTextLine { Text = "View changelog", BoundingRect = new RectangleF(5, 50, 100, 16), BackgroundColor = Color.FromArgb(13, 17, 23) }
            }};
            h.Engines.Engines = new object[] { new OrdinaryOcr(), new EnhancedOcr() };
            h.Provider.DetectEngine = engine => Task.FromResult(engine is EnhancedOcr ? primary : ordinary);
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            Check(h.Renderer.Blocks.Length == 2 && h.Translator.Calls == 2);
            Check(h.Translator.Requests.Contains("Latest changes") && h.Translator.Requests.Contains("View changelog"));
            Check(!h.Translator.Requests.Contains("Noisy body text"));
            Check(h.Renderer.Blocks[1].ScreenRect.Y == h.Area.Y + 50);
            Check(h.Renderer.Blocks[1].Background.R == 13 && h.Renderer.Blocks[1].Background.G == 17);
        });
        await Run("Supplemental whole-row OCR cannot paint over eight independent buttons", async h =>
        {
            h.Area = new RectangleF(100, 100, 700, 72);
            var primary = new TextDetectionResult { Score = 10, Lines = Enumerable.Range(0, 8).Select(index => new OcrTextLine {
                Text = "button " + index, BoundingRect = new RectangleF(5 + index * 80, 20, 60, 20),
                LayoutRect = new RectangleF(3 + index * 80, 15, 70, 30), IsCompact = true, BackgroundColor = Color.Black
            }).ToArray() };
            var ordinary = new TextDetectionResult { Score = 1, Lines = new[] {
                new OcrTextLine { Text = "merged whole row", BoundingRect = new RectangleF(5, 20, 620, 20), BackgroundColor = Color.Black }
            }};
            h.Engines.Engines = new object[] { new OrdinaryOcr(), new EnhancedOcr() };
            h.Provider.DetectEngine = engine => Task.FromResult(engine is EnhancedOcr ? primary : ordinary);
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            Check(h.Renderer.Blocks.Length == 8 && h.Translator.Calls == 8);
            Check(h.Renderer.Blocks.All(block => block.IsCompact && block.ScreenRect.Width == 70));
            Check(!h.Translator.Requests.Contains("merged whole row"));
        });
        await Run("Rows found by separate OCR engines divide their shared control without cropping glyphs", async h =>
        {
            h.Area = new RectangleF(100, 200, 300, 140);
            var sharedArea = new RectangleF(20, 10, 120, 100);
            var upperLine = new OcrTextLine { Text = "First option", BoundingRect = new RectangleF(35, 25, 70, 18),
                LayoutRect = sharedArea, IsCompact = true, BackgroundColor = Color.Black };
            var lowerLine = new OcrTextLine { Text = "Second option", BoundingRect = new RectangleF(35, 72, 80, 18),
                LayoutRect = sharedArea, IsCompact = true, BackgroundColor = Color.Black };
            h.Engines.Engines = new object[] { new OrdinaryOcr(), new EnhancedOcr() };
            h.Provider.DetectEngine = engine => Task.FromResult(new TextDetectionResult {
                Score = engine is EnhancedOcr ? 10 : 1,
                Lines = new[] { engine is EnhancedOcr ? upperLine : lowerLine }
            });
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            var upper = h.Renderer.Blocks.Single(block => block.CoverRect.Top == 224);
            var lower = h.Renderer.Blocks.Single(block => block.CoverRect.Top == 271);
            Check(h.Translator.Calls == 2 && h.Renderer.Blocks.Length == 2);
            Check(upper.ScreenRect == new RectangleF(120, 210, 120, 47.5f));
            Check(lower.ScreenRect == new RectangleF(120, 257.5f, 120, 52.5f));
            Check(upper.ScreenRect.Bottom == lower.ScreenRect.Top);
            Check(upper.ScreenRect.Contains(new RectangleF(135, 225, 70, 18))
                && lower.ScreenRect.Contains(new RectangleF(135, 272, 80, 18)));
            Check(upper.CoverRect == new RectangleF(134, 224, 72, 20)
                && lower.CoverRect == new RectangleF(134, 271, 82, 20));
            Check(upperLine.LayoutRect == sharedArea && lowerLine.LayoutRect == sharedArea);
        });
        await Run("Merged adjacent controls retain full layout despite a small safe-area overlap", async h =>
        {
            h.Area = new RectangleF(100, 200, 300, 140);
            h.Engines.Engines = new object[] { new OrdinaryOcr(), new EnhancedOcr() };
            h.Provider.DetectEngine = engine => Task.FromResult(new TextDetectionResult {
                Score = engine is EnhancedOcr ? 10 : 1,
                Lines = new[] { engine is EnhancedOcr
                    ? new OcrTextLine { Text = "Debug", BoundingRect = new RectangleF(35, 25, 60, 20),
                        LayoutRect = new RectangleF(20, 10, 110, 90), IsCompact = true, BackgroundColor = Color.Black }
                    : new OcrTextLine { Text = "Agent", BoundingRect = new RectangleF(155, 25, 60, 20),
                        LayoutRect = new RectangleF(125, 10, 110, 90), IsCompact = true, BackgroundColor = Color.Black }
                }
            });
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            Check(h.Renderer.Blocks.Length == 2 && h.Translator.Calls == 2);
            Check(h.Renderer.Blocks[0].ScreenRect == new RectangleF(120, 210, 110, 90));
            Check(h.Renderer.Blocks[1].ScreenRect == new RectangleF(225, 210, 110, 90));
        });
        await Run("Equal text discovered by different OCR engines remains at each distinct location", async h =>
        {
            h.Engines.Engines = new object[] { new OrdinaryOcr(), new EnhancedOcr() };
            h.Provider.DetectEngine = engine => Task.FromResult(new TextDetectionResult { Score = engine is EnhancedOcr ? 10 : 1, Lines = new[] {
                new OcrTextLine { Text = "View details", BoundingRect = new RectangleF(5, engine is EnhancedOcr ? 5 : 45, 100, 20), BackgroundColor = Color.White }
            }});
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            Check(h.Renderer.Blocks.Length == 2 && h.Translator.Calls == 1);
            Check(h.Renderer.Blocks.Select(block => block.ScreenRect.Y).Distinct().Count() == 2);
        });
        await Run("Old completion cannot clear a newer overlay", async h =>
        {
            var late = h.DelayTranslation();
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.Translator.Calls == 1);
            h.Translator.Translate = _ => Task.FromResult("new");
            h.Service.ProcessOnce(new RectangleF(300, 200, 128, 72));
            await Showing(h);
            late.SetResult("old");
            await Task.Delay(250);
            Check(h.Renderer.Visible && h.Renderer.Blocks[0].Translation == "new" && h.Renderer.Blocks[0].ScreenRect.X == 305);
        });
        await Run("After explicit invalidation stays idle until the next screenshot", async h =>
        {
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            h.Renderer.Invalidate();
            await Until(() => !h.Renderer.Visible);
            await Task.Delay(300);
            Check(h.Provider.Count == 1);
            var renders = h.Renderer.Renders;
            h.Service.ProcessOnce(new RectangleF(250, 200, 128, 72));
            await Until(() => h.Renderer.Renders > renders);
            Check(h.Renderer.Visible && h.Renderer.Blocks[0].ScreenRect.X == 255);
        });
        await Run("Cancellation while OCR runs rejects its result", async h =>
        {
            var late = Completion<TextDetectionResult>();
            h.Provider.Detect = () => late.Task;
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.Provider.Count == 1);
            h.Service.StopProcessing();
            late.SetResult(Harness.Detection());
            await Task.Delay(250);
            Check(h.Translator.Calls == 0 && h.Renderer.Renders == 0);
        });
        await Run("Queued rendering rechecks validity on execution", async h =>
        {
            h.Renderer.DeferRender = true;
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.Renderer.Pending != null);
            h.Renderer.Invalidate();
            h.Renderer.Pending();
            Check(h.Renderer.Renders == 0);
        });
        await Run("Initial screenshot failure reports failure and keeps Failed state", async h =>
        {
            h.Capture.Fail = true;
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.LastState == SnapshotState.Failed);
            Check(!h.Renderer.Visible && !h.Service.IsStarted && h.Provider.Count == 0 && h.Chat.Errors == 1);
            await Task.Delay(200);
            Check(h.LastState == SnapshotState.Failed);
        });
        await Run("Translation failure remains failed after cleanup", async h =>
        {
            h.Translator.Translate = _ => Task.FromException<string>(new Exception("offline"));
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.LastState == SnapshotState.Failed);
            await Task.Delay(200);
            Check(h.Chat.Errors == 1 && !h.Service.IsStarted && h.Renderer.Renders == 0);
            Check(h.LastState == SnapshotState.Failed && !h.States.Contains(SnapshotState.Withdrawn));
        });
        await Run("Batch failure remains failed after cleanup", async h =>
        {
            var batch = h.UseBatchTranslator();
            batch.Translate = (_, _) => Task.FromException<IReadOnlyList<string>>(new Exception("offline"));
            h.SetLines(13);
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.LastState == SnapshotState.Failed);
            await Task.Delay(200);
            Check(h.Chat.Errors == 1 && !h.Service.IsStarted && h.Renderer.Renders == 0);
            Check(h.LastState == SnapshotState.Failed && !h.States.Contains(SnapshotState.Withdrawn));
        });
        await Run("Incorrect batch result count fails without rendering mismatched translations", async h =>
        {
            var batch = h.UseBatchTranslator();
            batch.Translate = (_, _) => Task.FromResult<IReadOnlyList<string>>(new[] { "only one result" });
            h.Provider.Detect = () => Task.FromResult(Harness.Detection("hello", "world"));
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.LastState == SnapshotState.Failed);
            await Task.Delay(150);
            Check(h.Renderer.Renders == 0 && h.Chat.Errors == 1 && h.LastState == SnapshotState.Failed);
        });
        await Run("Blank batch result fails without displaying partial translation", async h =>
        {
            var batch = h.UseBatchTranslator();
            batch.Translate = (_, _) => Task.FromResult<IReadOnlyList<string>>(new[] { "valid translation", " " });
            h.Provider.Detect = () => Task.FromResult(Harness.Detection("hello", "world"));
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.LastState == SnapshotState.Failed);
            await Task.Delay(150);
            Check(h.Renderer.Renders == 0 && h.Chat.Errors == 1 && h.LastState == SnapshotState.Failed);
        });
        await Run("Selected source window reaches the native input monitor", async h =>
        {
            var source = new IntPtr(12345);
            h.Service.ProcessOnce(h.Area, source);
            await Showing(h);
            Check(h.Renderer.SourceWindow == source);
        });
        await Run("Tiny selections do not start OCR", async h =>
        {
            h.Service.ProcessOnce(new RectangleF(0, 0, 1, 1));
            await Task.Delay(200);
            Check(h.Provider.Count == 0 && !h.Service.IsStarted);
        });
        await ResourceChecks();
        Console.WriteLine($"{_passed} regression scenarios passed. OCR/network/native hooks are substituted; the production orchestration source is compiled directly.");
    }

    static async Task ResourceChecks()
    {
        await Run("Capture resources are disposed before a slow translation completes", async h =>
        {
            h.Capture.TrackCopies = true;
            var late = h.DelayTranslation();
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.Translator.Calls == 1);
            try
            {
                Check(h.Capture.Disposals == 1, "The screenshot capturer remains alive during the network wait.");
                CollectForTest();
                Check(h.Capture.Buffers.All(reference => !reference.IsAlive), "Network latency retains a raw screenshot buffer.");
            }
            finally { late.TrySetResult("translated"); }
            await Showing(h);
        });
        await Run("Raw screenshot buffers are collectible while the translation stays visible", async h =>
        {
            h.Capture.TrackCopies = true;
            h.Service.ProcessOnce(h.Area);
            await Showing(h);
            await Task.Delay(60);
            CollectForTest();
            Check(h.Capture.Buffers.Count >= 3 && h.Capture.Buffers.All(reference => !reference.IsAlive),
                "A displayed translation still roots a full screenshot buffer.");
            Check(h.Renderer.Visible && h.Service.IsStarted, "Releasing a screenshot must preserve its overlay.");
        });
        await Run("Repeated snapshots release every old screenshot and capturer", async h =>
        {
            h.Capture.TrackCopies = true;
            for (int iteration = 0; iteration < 24; iteration++)
            {
                h.Service.ProcessOnce(h.Area);
                await Showing(h);
                h.Service.StopProcessing();
                await Task.Delay(10);
            }
            CollectForTest();
            Check(h.Capture.Disposals == 24 && h.Capture.Buffers.Count >= 72);
            Check(h.Capture.Buffers.All(reference => !reference.IsAlive), "Repeated captures retain old image arrays.");
        });
        await Run("Failed OCR releases its screenshot buffers and capturer", async h =>
        {
            h.Capture.TrackCopies = true;
            h.Provider.Detect = () => Task.FromException<TextDetectionResult>(new InvalidOperationException("OCR unavailable"));
            h.Service.ProcessOnce(h.Area);
            await Until(() => h.LastState == SnapshotState.Failed);
            await Task.Delay(60);
            CollectForTest();
            Check(h.Capture.Disposals == 1 && h.Capture.Buffers.All(reference => !reference.IsAlive));
        });
    }

    // Forced collections are diagnostic assertions only; the application does not
    // force GC per screenshot or trim its working set to disguise retained memory.
    static void CollectForTest()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
    }

    static TaskCompletionSource<T> Completion<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    static Task Showing(Harness harness) => Until(() => harness.LastState == SnapshotState.Showing && harness.Renderer.Visible);
    static void Check(bool condition, string message = "Assertion failed") { if (!condition) throw new Exception(message); }
    static async Task Until(Func<bool> predicate)
    {
        var deadline = DateTime.UtcNow.AddSeconds(7);
        while (!predicate())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(20);
        }
    }
    static async Task Run(string name, Func<Harness, Task> test)
    {
        using var h = new Harness();
        try { await test(h); }
        catch (Exception ex) { throw new Exception("FAIL " + name, ex); }
        Interlocked.Increment(ref _passed);
        Console.WriteLine("PASS " + name);
    }
}

sealed class Harness : IDisposable
{
    public readonly FakeCapture Capture = new();
    public readonly FakeRenderer Renderer = new();
    public readonly FakeTranslator Translator = new();
    public readonly TranslatorFactory Factory = new();
    public readonly TranslationConfiguration Configuration = new();
    public readonly FakeChat Chat = new();
    public readonly OcrEnginesFactory Engines = new();
    public readonly TextDetectionProvider Provider = new() { Detect = () => Task.FromResult(Detection()) };
    public RectangleF Area = new(100, 100, 128, 72);
    public readonly TranslationProcessingService Service;
    public readonly ConcurrentQueue<SnapshotState> States = new();
    private int _lastState = (int)SnapshotState.Idle;
    public SnapshotState LastState => (SnapshotState)Volatile.Read(ref _lastState);

    public Harness()
    {
        Capture.Image = MakeScene();
        Factory.Translator = Translator;
        Service = new(Capture, Chat, Engines, Factory, new(), new(), Provider,
            Configuration, new(), new(), new(), Renderer, NullLogger<TranslationProcessingService>.Instance);
        Service.StateChanged += state => { States.Enqueue(state); Volatile.Write(ref _lastState, (int)state); };
    }
    public FakeBatchTranslator UseBatchTranslator()
    {
        var batch = new FakeBatchTranslator();
        Factory.Translator = batch;
        return batch;
    }
    public void SetLines(int count)
    {
        Area = new RectangleF(100, 100, 128, Math.Max(72, count * 25 + 10));
        Provider.Detect = () => Task.FromResult(Detection(Enumerable.Range(0, count).Select(index => "line " + index).ToArray()));
    }
    public TaskCompletionSource<string> DelayTranslation()
    {
        var source = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Translator.Translate = _ => source.Task;
        return source;
    }
    public static TextDetectionResult Detection(params string[] texts)
    {
        if (texts.Length == 0) texts = new[] { "hello" };
        return new() { Lines = texts.Select((text, index) => new OcrTextLine
        {
            Text = text, BoundingRect = new RectangleF(5, 5 + 25 * index, 60, 20), BackgroundColor = Color.White
        }).ToArray() };
    }
    public static byte[] MakeScene(int offset = 0, int brightness = 0, int backgroundBrightness = 0)
    {
        using var bitmap = new Bitmap(128, 72);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            var background = 20 + brightness + backgroundBrightness;
            graphics.Clear(Color.FromArgb(background, background, background));
            using var brush = new SolidBrush(Color.FromArgb(190 + brightness, 190 + brightness, 190 + brightness));
            for (var y = 8; y < 64; y += 12)
                for (var x = 8; x < 120; x += 16)
                    graphics.FillRectangle(brush, x + offset, y, 8, 6);
        }
        return Encode(bitmap);
    }
    public static byte[] MakeHoverScene()
    {
        using var bitmap = new Bitmap(128, 72);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Yellow);
            using var brush = new SolidBrush(Color.Navy);
            for (var x = 0; x < 128; x += 6) graphics.FillRectangle(brush, x, 0, 3, 72);
            graphics.FillRectangle(Brushes.White, 20, 20, 95, 35);
        }
        return Encode(bitmap);
    }
    private static byte[] Encode(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }
    public void Dispose() => Service.Dispose();
}
sealed class OrdinaryOcr { }
sealed class EnhancedOcr { }
sealed class UnsupportedEnhancedOcr { }
sealed class FakeCapture : ICapturerFactory, IScreenCapturer
{
    public volatile byte[] Image;
    public volatile bool Fail;
    public readonly ConcurrentQueue<byte[]> Frames = new();
    public int Captures, Disposals;
    public bool TrackCopies;
    public readonly ConcurrentQueue<WeakReference> Buffers = new();
    public int CaptureAttempts { get; set; }
    public RectangleF CaptureArea => default;
    public IScreenCapturer CreateCapturer(bool reliable) => this;
    public byte[] CaptureScreen()
    {
        if (Fail) throw new Exception("capture lost");
        var result = Frames.TryDequeue(out var frame) ? frame : Image;
        if (TrackCopies) { result = (byte[])result.Clone(); Buffers.Enqueue(new WeakReference(result)); }
        Interlocked.Increment(ref Captures);
        return result;
    }
    public byte[] CaptureScreen(RectangleF area) => CaptureScreen();
    public void Initialize() { }
    public void Dispose() { Interlocked.Increment(ref Disposals); }
}
sealed class FakeTranslator : ITranslator
{
    public int Calls, Active, MaxActive;
    public readonly ConcurrentQueue<string> Requests = new();
    public Func<string, Task<string>> Translate = _ => Task.FromResult("translated");
    public async Task<string> TranslateTextAsync(string text)
    {
        Interlocked.Increment(ref Calls);
        Requests.Enqueue(text);
        var active = Interlocked.Increment(ref Active);
        RecordMaximum(ref MaxActive, active);
        try { return await Translate(text); }
        finally { Interlocked.Decrement(ref Active); }
    }
    public static void RecordMaximum(ref int maximum, int value)
    {
        int prior;
        do { prior = Volatile.Read(ref maximum); if (value <= prior) return; }
        while (Interlocked.CompareExchange(ref maximum, value, prior) != prior);
    }
}
sealed class FakeBatchTranslator : ITranslator, IBatchTranslator
{
    public int Calls, SingleCalls, Active, MaxActive;
    public readonly ConcurrentQueue<string[]> Requests = new();
    public Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<string>>> Translate =
        (lines, _) => Task.FromResult<IReadOnlyList<string>>(lines.Select(text => "translated:" + text).ToArray());
    public Task<string> TranslateTextAsync(string text)
    {
        Interlocked.Increment(ref SingleCalls);
        throw new InvalidOperationException("Batch translators must be invoked through TranslateLinesAsync.");
    }
    public async Task<IReadOnlyList<string>> TranslateLinesAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref Calls);
        Requests.Enqueue(texts.ToArray());
        var active = Interlocked.Increment(ref Active);
        FakeTranslator.RecordMaximum(ref MaxActive, active);
        try { return await Translate(texts, cancellationToken); }
        finally { Interlocked.Decrement(ref Active); }
    }
}
sealed class FakeRenderer : IOverlayRenderer
{
    private readonly object _gate = new();
    public volatile bool Visible;
    public int Renders;
    public volatile OverlayBlock[] Blocks = Array.Empty<OverlayBlock>();
    public Action Invalidate;
    public IntPtr SourceWindow;
    public bool DeferRender;
    public Action Pending;
    public void BeginSnapshot(RectangleF area, Action invalidate, Func<bool> isCurrent, IntPtr sourceWindow = default)
    {
        lock (_gate) { if (isCurrent()) { Invalidate = invalidate; SourceWindow = sourceWindow; } }
    }
    public void Render(IEnumerable<OverlayBlock> blocks, Func<bool> isCurrent)
    {
        var frame = blocks.ToArray();
        Action render = () =>
        {
            lock (_gate)
            {
                if (!isCurrent()) return;
                Blocks = frame;
                Visible = true;
                Interlocked.Increment(ref Renders);
            }
        };
        if (DeferRender) Pending = render;
        else render();
    }
    public void Clear(Func<bool> isCurrent = null)
    {
        lock (_gate) { if (isCurrent == null || isCurrent()) Visible = false; }
    }
}
sealed class FakeChat : IChatTextMediator
{
    public int Errors;
    public void SendText(string text, bool success) { if (!success) Interlocked.Increment(ref Errors); }
    public void SendText(string text, Translumo.Infrastructure.TextTypes type) { }
}
