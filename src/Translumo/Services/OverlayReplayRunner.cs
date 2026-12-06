using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using Translumo.Processing.Overlay;
using MediaColor = System.Windows.Media.Color;

namespace Translumo.Services
{
    // Repaint a recorded diagnostic without calling OCR, translation or screen capture.
    internal static class OverlayReplayRunner
    {
        internal static void Run(string[] args)
        {
            string Value(string name) { int at = Array.IndexOf(args, name); return at >= 0 && at + 1 < args.Length ? args[at + 1] : null; }
            var output = Value("--replay-output") ?? Path.Combine(AppContext.BaseDirectory, "replayed-overlay.png");
            try
            {
                var screenshot = File.ReadAllBytes(Value("--diagnose-image") ?? throw new ArgumentException("An input image is required."));
                using var report = JsonDocument.Parse(File.ReadAllText(Value("--replay-overlay") ?? throw new ArgumentException("A diagnostic report is required.")));
                using var stream = new MemoryStream(screenshot);
                using var image = new Bitmap(stream);
                var stage = report.RootElement.GetProperty("Stages").EnumerateArray().First(item => item.GetProperty("Stage").GetString() == "Production overlay layout export");
                var blocks = new List<OverlayBlock>();
                foreach (var item in stage.GetProperty("Blocks").EnumerateArray())
                {
                    var rect = ReadRect(item.GetProperty("ScreenRect"));
                    var cover = ReadRect(item.GetProperty("CoverRect"));
                    var background = item.TryGetProperty("Background", out var bg) ? ReadColor(bg.GetString()) : SampleBackground(image, cover);
                    var bright = background.R * .299 + background.G * .587 + background.B * .114 > 128;
                    blocks.Add(new OverlayBlock { Translation = item.GetProperty("Translation").GetString(), ScreenRect = rect, CoverRect = cover,
                        SourceTextHeight = item.GetProperty("SourceTextHeight").GetSingle(), IsCompact = item.GetProperty("IsCompact").GetBoolean(),
                        SourceLineCount = item.TryGetProperty("SourceLineCount", out var rows) ? rows.GetInt32() : 1,
                        RightToLeft = item.TryGetProperty("RightToLeft", out var rtl) && rtl.GetBoolean(),
                        BackgroundPatch = item.TryGetProperty("BackgroundPatch", out var patch) && patch.ValueKind == JsonValueKind.String ? patch.GetBytesFromBase64() : null,
                        Background = background, TextColor = item.TryGetProperty("TextColor", out var fg) ? ReadColor(fg.GetString())
                            : bright ? MediaColor.FromRgb(20, 20, 20) : MediaColor.FromRgb(235, 235, 235) });
                }
                var layouts = OverlayPreviewRenderer.WritePng(screenshot, blocks, output);
                File.WriteAllText(output + ".json", JsonSerializer.Serialize(new { Note = "Offline replay of recorded translations; no API call or desktop capture.",
                    Layouts = layouts, Colors = blocks.Select(block => new { Background = block.Background.ToString(), TextColor = block.TextColor.ToString() }) },
                    new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception error) { File.WriteAllText(output + ".error.txt", error.ToString()); }
        }

        internal static IReadOnlyDictionary<string, string> ReadTranslations(string path)
        {
            using var report = JsonDocument.Parse(File.ReadAllText(path));
            var stages = report.RootElement.GetProperty("Stages").EnumerateArray().ToArray();
            var regions = stages.First(stage => stage.TryGetProperty("Regions", out _)).GetProperty("Regions");
            var blocks = stages.First(stage => stage.GetProperty("Stage").GetString() == "Production overlay layout export").GetProperty("Blocks").EnumerateArray().ToArray();
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var block in blocks)
                if (block.TryGetProperty("SourceText", out var text) && !string.IsNullOrWhiteSpace(text.GetString()))
                    result[text.GetString()] = block.GetProperty("Translation").GetString();
            foreach (var region in regions.EnumerateArray())
            {
                var original = ReadRect(region.GetProperty("BoundingRect"));
                var match = blocks.FirstOrDefault(block => ReadRect(block.GetProperty("CoverRect")).Contains(original));
                if (match.ValueKind != JsonValueKind.Undefined)
                    result[region.GetProperty("Text").GetString()] = match.GetProperty("Translation").GetString();
            }
            return result;
        }

        private static RectangleF ReadRect(JsonElement item) => new RectangleF(item.GetProperty("X").GetSingle(), item.GetProperty("Y").GetSingle(), item.GetProperty("Width").GetSingle(), item.GetProperty("Height").GetSingle());
        private static MediaColor ReadColor(string text) => (MediaColor)System.Windows.Media.ColorConverter.ConvertFromString(text);

        private static MediaColor SampleBackground(Bitmap image, RectangleF rect)
        {
            var bounds = Rectangle.Intersect(Rectangle.Ceiling(rect), new Rectangle(0, 0, image.Width, image.Height));
            var colors = new Dictionary<int, int>();
            for (int y = bounds.Top; y < bounds.Bottom; y += 2)
                for (int x = bounds.Left; x < bounds.Right; x += 2)
                {
                    int color = image.GetPixel(x, y).ToArgb();
                    colors.TryGetValue(color, out var count);
                    colors[color] = count + 1;
                }
            var dominant = Color.FromArgb(colors.OrderByDescending(pair => pair.Value).First().Key);
            return MediaColor.FromRgb(dominant.R, dominant.G, dominant.B);
        }
    }
}
