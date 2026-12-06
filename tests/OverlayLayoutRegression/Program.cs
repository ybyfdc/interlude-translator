using System.Drawing;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.Json;
using Translumo.Processing.Overlay;

static class Program
{
    private static int _passed;

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length == 4 && args[0] == "--replay-async")
        {
            var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            application.Startup += async (_, _) =>
            {
                await Task.Delay(100);
                Replay(args[1], args[2], args[3]);
                application.Shutdown();
            };
            application.Run();
            return;
        }
        if (args.Length == 4 && args[0] == "--replay")
        {
            Replay(args[1], args[2], args[3]);
            return;
        }
        Run("Short button label stays on one vertically centered line", () =>
        {
            var block = Block("调试", 98, 36, 18, true);
            var layout = Fits(block);
            Check(layout.LineCount == 1 && !layout.IsWrapped);
            Check(Math.Abs(layout.OffsetY - (layout.Height - layout.TextHeight) / 2) < 0.001);
            Check(layout.FontSize >= 20 && layout.FontSize <= 18 * 1.2 + 0.001,
                $"A short button label should remain readable: {layout.FontSize:F2}px.");
            Check(layout.TextHeight >= 18, "Visible CJK glyphs should match the original label height.");
        });
        Run("A twenty-pixel source line uses visible glyph height rather than invisible font margins", () =>
        {
            foreach (string text in new[] { "自动", "调试", "创建问题" })
            {
                var layout = Fits(Block(text, 160, 20, 20, false));
                Check(layout.FontSize >= 18.8, $"{text}: font remained unnecessarily small at {layout.FontSize:F2}px.");
                Check(layout.TextHeight >= 17.5, $"{text}: visible glyph height is only {layout.TextHeight:F2}px.");
                Check(layout.LineCount == 1);
            }
        });
        Run("Generous single-line regions use the original source scale consistently", () =>
        {
            foreach (string text in new[] { "自动", "创建问题", "Git", "Pull requests", "Agj" })
            {
                var layout = Fits(Block(text, 240, 38, 20, true));
                Check(Math.Abs(layout.FontSize - 24) < 0.01,
                    $"{text}: a short label was reduced despite available space: {layout.FontSize:F2}px.");
                Check(layout.LineCount == 1 && !layout.IsWrapped);
            }
        });
        Run("Long Chinese control label uses at most two complete lines", () =>
        {
            const string text = "仅限当前所有代码仓库的拉取请求";
            var layout = Fits(Block(text, 102, 40, 18, true));
            Check(layout.Text == text && layout.LineCount <= 2);
            Check(layout.IsWrapped && layout.LineCount == 2);
        });
        Run("Long English button label fits without an ellipsis", () =>
        {
            const string text = "Optimized for all repositories and pull requests";
            var layout = Fits(Block(text, 110, 38, 18, true));
            Check(layout.Text == text && layout.LineCount <= 2);
        });
        Run("Tiny label can shrink below the previous overflowing six-pixel floor", () =>
        {
            var layout = Fits(Block("代码仓库", 10, 8, 8, true));
            Check(layout.FontSize > 0 && layout.FontSize < 6 && layout.LineCount <= 2);
        });
        Run("Paragraph preserves all lines and all original text", () =>
        {
            const string text = "第一行说明，所有文字都应当保留。\n第二段继续解释如何截图翻译，不应直接截断成省略号。\n最后一行。";
            var layout = Fits(Block(text, 155, 110, 20, false));
            Check(layout.Text == text && layout.LineCount >= 3);
        });
        Run("Unbroken long English token is constrained to its paragraph", () =>
        {
            const string text = "ExtremelyLongRepositoryIdentifierWithoutAnyWhitespaceToWrap";
            var layout = Fits(Block(text, 70, 32, 18, false));
            Check(layout.Text == text);
        });
        Run("Explicit compact newlines become spaces without losing words", () =>
        {
            var layout = Fits(Block("Pull\r\nrequests", 86, 38, 18, true));
            Check(layout.Text == "Pull requests" && layout.LineCount <= 2);
        });
        Run("Physical pixel rectangles and source height scale consistently at 150 percent", () =>
        {
            var one = Fits(Block("全部代码仓库", 120, 36, 18, true));
            var scaled = Fits(Block("全部代码仓库", 180, 54, 27, true), 1.5, 1.5, 1.5);
            Check(Math.Abs(one.Width - scaled.Width) < 0.001);
            Check(Math.Abs(one.Height - scaled.Height) < 0.001);
            Check(Math.Abs(one.FontSize - scaled.FontSize) < 0.1);
        });
        Run("Nonuniform DPI scales each physical dimension independently", () =>
        {
            var layout = Fits(Block("创建问题", 160, 54, 27, true), 2, 1.5, 1.5);
            Check(layout.Width == 80 && layout.Height == 36);
        });
        Run("Legacy blocks without source height remain valid", () =>
        {
            var block = Block("旧版兼容文本", 100, 20, 0, false);
            Check(Fits(block).FontSize > 0);
        });
        Run("Zero and empty rectangles do not throw", () =>
        {
            var empty = OverlayTextLayout.Measure(Block(null, 0, 0, 0, true), 0, double.NaN, 0);
            Check(empty.Width == 0 && empty.Height == 0 && empty.LineCount == 0);
            var element = OverlayTextLayout.CreateElement(Block("", 10, 10, 0, false), 1, 1, 1);
            element.Measure(new System.Windows.Size(10, 10));
            element.Arrange(new Rect(0, 0, 10, 10));
            Check(element.ActualWidth == 10 && element.ActualHeight == 10);
        });
        Run("Whitespace without visible glyphs does not produce invalid geometry", () =>
        {
            var layout = Fits(Block(" \t ", 100, 30, 18, false));
            Check(layout.TextWidth == 0 && layout.TextHeight == 0);
        });
        Run("Production element renders inside its measured region", () =>
        {
            var block = Block("创建问题", 100, 36, 18, true);
            var layout = Fits(block);
            var element = OverlayTextLayout.CreateElement(block, 1, 1, 1);
            element.Measure(new System.Windows.Size(layout.Width, layout.Height));
            element.Arrange(new Rect(0, 0, layout.Width, layout.Height));
            var bitmap = new RenderTargetBitmap(100, 36, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(element);
            var pixels = new byte[100 * 36 * 4];
            bitmap.CopyPixels(pixels, 100 * 4, 0);
            Check(pixels.Where((value, index) => index % 4 == 3).Any(value => value > 0), "No glyphs were rendered.");
            Check(element.ActualWidth == layout.Width && element.ActualHeight == layout.Height);
        });
        Run("Direct diagnostic drawing matches the actual overlay element", () =>
        {
            var block = Block("创建问题", 100, 36, 18, true);
            var layout = Fits(block);
            var element = OverlayTextLayout.CreateElement(block, 1, 1, 1);
            element.Measure(new System.Windows.Size(100, 36));
            element.Arrange(new Rect(0, 0, 100, 36));
            var actual = new RenderTargetBitmap(100, 36, 96, 96, PixelFormats.Pbgra32);
            actual.Render(element);
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
                OverlayTextLayout.Draw(drawing, layout, new System.Windows.Point(0, 0));
            var direct = new RenderTargetBitmap(100, 36, 96, 96, PixelFormats.Pbgra32);
            direct.Render(visual);
            var actualPixels = new byte[100 * 36 * 4];
            var directPixels = new byte[actualPixels.Length];
            actual.CopyPixels(actualPixels, 100 * 4, 0);
            direct.CopyPixels(directPixels, 100 * 4, 0);
            Check(actualPixels.SequenceEqual(directPixels), "Diagnostic and live overlay glyphs differ.");
        });
        Run("Repeated batch bitmap exports always draw every translated label", () =>
        {
            string[] labels = { "调试", "创建问题", "全部代码仓库", "拉取请求", "编写代码", "自动",
                "Optimized for balance", "请先选择当前代码仓库", "设置", "阅读", "框选", "下一幕" };
            double[] scales = { 1, 1.25, 1.5, 2 };
            for (int batch = 0; batch < 24; batch++)
            {
                var visual = new DrawingVisual();
                using (var drawing = visual.RenderOpen())
                {
                    for (int slot = 0; slot < 24; slot++)
                    {
                        double scale = scales[(batch + slot) % scales.Length];
                        var block = Block(labels[(batch + slot) % labels.Length],
                            (float)(100 * scale), (float)(36 * scale), (float)(18 * scale), true);
                        var layout = Fits(block, scale, scale, scale);
                        OverlayTextLayout.Draw(drawing, layout, new System.Windows.Point(
                            (slot % 6) * 100, (slot / 6) * 36));
                    }
                }
                var bitmap = new RenderTargetBitmap(600, 144, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var pixels = new byte[600 * 144 * 4];
                bitmap.CopyPixels(pixels, 600 * 4, 0);
                for (int slot = 0; slot < 24; slot++)
                {
                    int left = (slot % 6) * 100, top = (slot / 6) * 36;
                    bool hasGlyph = false;
                    for (int y = top; y < top + 36 && !hasGlyph; y++)
                        for (int x = left; x < left + 100; x++)
                            if (pixels[(y * 600 + x) * 4 + 3] > 0) { hasGlyph = true; break; }
                    Check(hasGlyph, $"Batch {batch}, label {slot}: glyphs disappeared.");
                }
            }
        });
        Run("Frozen glyph outlines render after formatted text is released", () =>
        {
            var block = Block("阿哈的翻译", 130, 36, 18, true);
            block.TextColor = System.Windows.Media.Color.FromRgb(235, 235, 235);
            var layout = Fits(block);
            Check(layout.TextGeometry.IsFrozen && layout.Foreground.IsFrozen);
            layout.Formatted = null;
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
                OverlayTextLayout.Draw(drawing, layout, new System.Windows.Point(0, 0));
            var bitmap = new RenderTargetBitmap(130, 36, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixels = new byte[130 * 36 * 4];
            bitmap.CopyPixels(pixels, 130 * 4, 0);
            Check(pixels.Where((value, index) => index % 4 == 3).Any(value => value > 0),
                "The drawing still depends on deferred formatted text.");
        });
        Run("Peer card headlines share a font size while metadata stays smaller", () =>
        {
            var headings = new[]
            {
                Block("New tools let you ask questions, write code, and work faster with your team.", 350, 100, 26, false),
                Block("Explore new gameplay and discover a new way to play with your friends.", 350, 100, 26, false),
                Block("The latest news and updates from the community.", 350, 100, 26, false)
            };
            foreach (var heading in headings) heading.SourceLineCount = 3;
            var metadata = Block("Yesterday", 120, 20, 15, false);
            var layouts = OverlayTextLayout.MeasureBatch(headings.Append(metadata).ToArray(), 1, 1, 1);
            Check(layouts.Take(3).Max(l => l.FontSize) - layouts.Take(3).Min(l => l.FontSize) < .01);
            Check(layouts[3].FontSize < layouts[0].FontSize);
            Check(layouts.Take(3).All(l => Math.Abs(l.OffsetY - l.PaddingY) < .01));
        });
        Run("A crowded peer cannot reduce roomy headlines to its smaller font", () =>
        {
            var roomy = Block("比尔·盖茨之女面临欺诈指控，其初创公司的日收入从8万美元暴跌至……", 639, 169, 33, false);
            var second = Block("阅读社区的最新消息，发现更多有趣的故事。", 639, 169, 33, false);
            var crowded = Block(string.Concat(Enumerable.Repeat("A particularly long headline has much less available vertical space. ", 5)), 639, 70, 33, false);
            foreach (var block in new[] { roomy, second, crowded }) block.SourceLineCount = 3;
            var beforePeer = Fits(roomy);
            var layouts = OverlayTextLayout.MeasureBatch(new[] { roomy, second, crowded }, 1, 1, 1);
            Check(layouts[2].FontSize < beforePeer.FontSize * .85, "Fixture must include a genuinely constrained peer.");
            Check(layouts[0].FontSize >= beforePeer.FontSize - .5 && layouts[1].FontSize >= 39,
                "An unusually long translation shrank the other headings.");
            Check(layouts[0].TextHeight > 65 && layouts[0].LineCount >= 2);
        });
        Run("The supplied news headline stays large at four display scales", () =>
        {
            foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
            {
                var block = Block("比尔·盖茨之女面临欺诈指控，其初创公司的日收入从8万美元暴跌至……",
                    (float)(639 * scale), (float)(169 * scale), (float)(33 * scale), false);
                block.SourceLineCount = 3;
                var layout = Fits(block, scale, scale, scale);
                Check(layout.FontSize >= 39 && layout.LineCount >= 2 && layout.LineCount <= 3,
                    $"Headline lost its original scale at {scale:P0}: {layout.FontSize:F2}px.");
            }
        });
        Run("RTL translations keep their direction and align within the region", () =>
        {
            foreach (var text in new[] { "اطّلع على آخر التحديثات وافتح الإعدادات", "آخرین به‌روزرسانی‌ها را بخوانید" })
            {
                var block = Block(text, 320, 80, 24, false); block.SourceLineCount = 3;
                var layout = Fits(block);
                Check(layout.RightToLeft && layout.OffsetX >= layout.PaddingX);
            }
        });
        Run("All 34 supported target language scripts fit at four display scales", () =>
        {
            string[] labels = { "Read the latest updates", "Читайте последние обновления", "阅读最新更新", "最新の更新を読む", "최신 업데이트 읽기",
                "Leggi gli ultimi aggiornamenti", "Lire les dernières actualités", "Neueste Updates lesen", "Leer las últimas novedades", "Ler as últimas atualizações",
                "Đọc các cập nhật mới nhất", "Son güncellemeleri okuyun", "อ่านการอัปเดตล่าสุด", "اقرأ آخر التحديثات", "Διαβάστε τις τελευταίες ενημερώσεις",
                "Leia as últimas atualizações", "Przeczytaj najnowsze aktualizacje", "Чытайце апошнія абнаўленні", "آخرین به‌روزرسانی‌ها را بخوانید", "Baca pembaruan terbaru",
                "Прочетете последните актуализации", "Přečtěte si nejnovější aktualizace", "Læs de seneste opdateringer", "Loe uusimaid värskendusi", "Lue uusimmat päivitykset",
                "Olvassa el a legfrissebb híreket", "Skaitykite naujausius atnaujinimus", "Lasiet jaunākos atjauninājumus", "Lees de nieuwste updates", "Citiți ultimele actualizări",
                "Prečítajte si najnovšie aktualizácie", "Preberite najnovejše posodobitve", "Läs de senaste uppdateringarna", "Читайте останні оновлення" };
            Check(labels.Length == 34);
            foreach (var text in labels)
                foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
                {
                    var layout = Fits(Block(text, (float)(310 * scale), (float)(64 * scale), (float)(22 * scale), false), scale, scale, scale);
                    Check(layout.TextWidth > 0 && layout.TextHeight > 0);
                }
        });
        Console.WriteLine($"Passed {_passed} overlay layout regression checks.");
    }

    static void Replay(string reportPath, string screenshotPath, string outputDirectory)
    {
        using var report = JsonDocument.Parse(System.IO.File.ReadAllText(reportPath));
        var entries = report.RootElement.GetProperty("Stages").EnumerateArray()
            .First(stage => stage.TryGetProperty("Blocks", out _)).GetProperty("Blocks");
        RectangleF ReadRect(JsonElement item) => new(item.GetProperty("X").GetSingle(),
            item.GetProperty("Y").GetSingle(), item.GetProperty("Width").GetSingle(), item.GetProperty("Height").GetSingle());
        System.Windows.Media.Color ReadColor(JsonElement entry, string name, System.Windows.Media.Color fallback)
        {
            if (!entry.TryGetProperty(name, out var color)) return fallback;
            if (color.ValueKind == JsonValueKind.String)
                return (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color.GetString());
            return System.Windows.Media.Color.FromArgb(color.TryGetProperty("A", out var alpha) ? alpha.GetByte() : (byte)255,
                color.GetProperty("R").GetByte(), color.GetProperty("G").GetByte(), color.GetProperty("B").GetByte());
        }
        var blocks = entries.EnumerateArray().Select(entry => new OverlayBlock
        {
            ScreenRect = ReadRect(entry.GetProperty("ScreenRect")),
            CoverRect = ReadRect(entry.GetProperty("CoverRect")),
            Translation = entry.GetProperty("Translation").GetString(),
            SourceTextHeight = entry.GetProperty("SourceTextHeight").GetSingle(),
            IsCompact = entry.GetProperty("IsCompact").GetBoolean(),
            TextColor = ReadColor(entry, "TextColor", Colors.White),
            Background = ReadColor(entry, "Background", Colors.Black)
        }).ToArray();
        var source = BitmapFrame.Create(new Uri(System.IO.Path.GetFullPath(screenshotPath)),
            BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        System.IO.Directory.CreateDirectory(outputDirectory);
        foreach (string method in new[] { "direct", "geometry" })
        {
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
            {
                drawing.DrawImage(source, new Rect(0, 0, source.PixelWidth, source.PixelHeight));
                foreach (var block in blocks)
                    drawing.DrawRectangle(new SolidColorBrush(block.Background), null,
                        new Rect(block.CoverRect.X, block.CoverRect.Y, block.CoverRect.Width, block.CoverRect.Height));
                foreach (var block in blocks)
                {
                    var layout = OverlayTextLayout.Measure(block, 1, 1, 1);
                    Console.WriteLine($"{method}: {block.Translation}; {layout.FontSize} px, {layout.LineCount} lines, color={block.TextColor}");
                    if (method == "direct")
                        OverlayTextLayout.Draw(drawing, layout, new System.Windows.Point(block.ScreenRect.X, block.ScreenRect.Y));
                    else
                    {
                        drawing.PushTransform(new TranslateTransform(block.ScreenRect.X, block.ScreenRect.Y));
                        drawing.DrawGeometry(new SolidColorBrush(block.TextColor), null, layout.TextGeometry);
                        drawing.Pop();
                    }
                }
            }
            var bitmap = new RenderTargetBitmap(source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = System.IO.File.Create(System.IO.Path.Combine(outputDirectory, method + ".png"));
            encoder.Save(output);
        }
    }

    static OverlayBlock Block(string text, float width, float height, float sourceHeight, bool compact) => new()
    {
        ScreenRect = new RectangleF(0, 0, width, height),
        Translation = text,
        SourceTextHeight = sourceHeight,
        IsCompact = compact,
        TextColor = Colors.White
    };

    static OverlayTextLayoutResult Fits(OverlayBlock block, double dpiX = 1, double dpiY = 1, double pixelsPerDip = 1)
    {
        var layout = OverlayTextLayout.Measure(block, dpiX, dpiY, pixelsPerDip);
        Check(layout.FontSize > 0);
        Check(layout.TextWidth <= layout.AvailableWidth + 0.01, $"Width overflow: {layout.TextWidth} / {layout.AvailableWidth}");
        Check(layout.TextHeight <= layout.AvailableHeight + 0.01, $"Height overflow: {layout.TextHeight} / {layout.AvailableHeight}");
        Check(layout.OffsetX >= 0 && layout.OffsetY >= 0);
        Check(layout.OffsetX + layout.TextWidth <= layout.Width + 0.01);
        Check(layout.OffsetY + layout.TextHeight <= layout.Height + 0.01);
        if (!layout.TextGeometry.Bounds.IsEmpty)
        {
            var bounds = layout.TextGeometry.Bounds;
            Check(Math.Abs(bounds.X - layout.OffsetX) < 0.01 && Math.Abs(bounds.Y - layout.OffsetY) < 0.01,
                "The measured visible glyph position and frozen drawing disagree.");
            Check(bounds.Left >= -0.01 && bounds.Top >= -0.01
                && bounds.Right <= layout.Width + 0.01 && bounds.Bottom <= layout.Height + 0.01,
                $"Visible glyphs extend beyond their safe text rectangle: {bounds}.");
        }
        return layout;
    }

    static void Check(bool condition, string message = "Assertion failed")
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static void Run(string name, Action test)
    {
        test();
        _passed++;
        Console.WriteLine($"PASS {name}");
    }
}
