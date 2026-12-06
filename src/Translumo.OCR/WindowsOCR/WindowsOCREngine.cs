using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using Translumo.Infrastructure.Language;

namespace Translumo.OCR.WindowsOCR
{
    public class WindowsOCREngine : IOCREngine
    {
        public Languages DetectionLanguage => LanguageDescriptor.Language;
        public virtual int Confidence => 5;
        public virtual byte PrimaryPriority => 10;
        public bool SecondaryPrimaryCheck => true;

        protected readonly OcrEngine MsEngine;
        protected readonly LanguageDescriptor LanguageDescriptor;

        protected ImageFormat ImgFormat;
        protected virtual bool AllowPaddingRetry => true;

        public WindowsOCREngine(LanguageDescriptor languageDescriptor)
        {
            LanguageDescriptor = languageDescriptor;
            MsEngine = OcrEngine.TryCreateFromLanguage(new Language(LanguageDescriptor.Code));
            ImgFormat = ImageFormat.Tiff;
        }

        public string[] GetTextLines(byte[] image)
        {
            return GetTextLinesWithRects(image).Select(l => l.Text).ToArray();
        }

        public OcrTextLine[] GetTextLinesWithRects(byte[] image)
        {
            if (MsEngine == null)
                return [];

            using var stream = new MemoryStream(image);
            using var original = new Bitmap(stream);
            bool asian = DetectionLanguage is Languages.Chinese or Languages.Japanese or Languages.Korean;
            int scale = asian ? Math.Min(3, Math.Max(1, (int)(OcrEngine.MaxImageDimension / Math.Max(original.Width, original.Height)))) : 1;
            using var enlarged = scale == 1 ? (Bitmap)original.Clone() : new Bitmap(original.Width * scale, original.Height * scale);
            if (scale > 1)
            {
                using var graphics = Graphics.FromImage(enlarged);
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                graphics.DrawImage(original, new Rectangle(0, 0, enlarged.Width, enlarged.Height));
            }
            using var bitmap = PreProcess(enlarged);

            var words = RecognizeWords(bitmap, original, 0, scale);
            const int padding = 16;
            if (AllowPaddingRetry && words.Length == 0 && bitmap.Height <= 128
                && bitmap.Width + padding * 2 <= OcrEngine.MaxImageDimension
                && bitmap.Height + padding * 2 <= OcrEngine.MaxImageDimension)
            {
                // Windows OCR can miss an otherwise legible line when a selection is
                // very short. Give it margin only after an empty result; preserve the
                // original pixels and restore every word to screenshot coordinates.
                using var padded = new Bitmap(bitmap.Width + padding * 2, bitmap.Height + padding * 2);
                using (var graphics = Graphics.FromImage(padded))
                {
                    graphics.Clear(SampleBackgroundColor(bitmap, new RectangleF(0, 0, bitmap.Width, bitmap.Height)));
                    graphics.DrawImageUnscaled(bitmap, padding, padding);
                }
                words = RecognizeWords(padded, original, padding, scale);
            }

            var mergedLines = OcrLayoutAnalyzer.Build(original, words, LanguageDescriptor.UseSpaceRemover);
            // 对每个最终行采样原文背景色（区域内多数票颜色）
            foreach (var line in mergedLines)
            {
                line.BackgroundColor = TextSurfaceAnalyzer.Analyze(original, line.BoundingRect).Background;
            }

            return mergedLines.ToArray();
        }

        private OcrLayoutWord[] RecognizeWords(Bitmap bitmap, Bitmap original, int padding, float scale)
        {
            SoftwareBitmap softwareBitmap;
            using (var randStream = new InMemoryRandomAccessStream())
            {
                bitmap.Save(randStream.AsStream(), ImgFormat);
                var decoder = BitmapDecoder.CreateAsync(randStream).AsTask().Result;
                softwareBitmap = decoder.GetSoftwareBitmapAsync().AsTask().Result;
            }

            using var ownedSoftwareBitmap = softwareBitmap;
            OcrResult result = MsEngine.RecognizeAsync(ownedSoftwareBitmap).AsTask().Result;

            OcrLayoutWord Locate(OcrWord word)
                {
                    var box = new RectangleF(((float)word.BoundingRect.X - padding) / scale, ((float)word.BoundingRect.Y - padding) / scale,
                        (float)word.BoundingRect.Width / scale, (float)word.BoundingRect.Height / scale);
                    box.Intersect(new RectangleF(0, 0, original.Width, original.Height));
                    return new OcrLayoutWord
                    {
                        Text = word.Text,
                        Bounds = box,
                        IsLink = IsLikelyLinkColor(original, box)
                    };
                }
            var words = result.Lines.SelectMany(line => line.Words).Select(Locate)
                .Where(word => !string.IsNullOrWhiteSpace(word.Text)
                    && word.Bounds.Width > 0 && word.Bounds.Height > 0)
                .ToList();
            if (DetectionLanguage is Languages.Chinese or Languages.Japanese or Languages.Korean)
            {
                var english = OcrEngine.TryCreateFromLanguage(new Language("en-US"));
                if (english != null)
                {
                    var extra = english.RecognizeAsync(ownedSoftwareBitmap).AsTask().Result.Lines.SelectMany(line => line.Words)
                        .Where(word => word.Text.Count(char.IsAsciiLetter) >= 2
                            && word.Text.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ',' or ':')).Select(Locate);
                    foreach (var latin in extra)
                    {
                        var overlaps = words.Where(word =>
                        {
                            var intersection = RectangleF.Intersect(word.Bounds, latin.Bounds);
                            return intersection.Width * intersection.Height > Math.Min(word.Bounds.Width * word.Bounds.Height,
                                latin.Bounds.Width * latin.Bounds.Height) * .6;
                        }).ToArray();
                        if (!overlaps.Any(word => word.Text.Any(char.IsAsciiLetter)
                            && word.Text.All(c => char.IsAscii(c)))) continue;
                        foreach (var word in overlaps.Where(w => w.Text.All(char.IsAscii))) words.Remove(word);
                        words.Add(latin);
                    }
                }
            }
            return words.ToArray();
        }

        /// <summary>
        /// 采样区域背景色：遍历像素（隔行隔列），量化后取出现次数最多的颜色。
        /// 文字笔画占比小、背景占比大，多数票即背景色。
        /// </summary>
        private static System.Drawing.Color SampleBackgroundColor(Bitmap bmp, RectangleF rect)
        {
            try
            {
                var roi = Rectangle.Round(rect);
                roi.Intersect(new Rectangle(0, 0, bmp.Width, bmp.Height));
                if (roi.Width < 2 || roi.Height < 2) return System.Drawing.Color.White;

                var counts = new Dictionary<int, (int Count, long R, long G, long B)>();
                for (int y = roi.Top; y < roi.Bottom; y += 2)
                {
                    for (int x = roi.Left; x < roi.Right; x += 2)
                    {
                        var c = bmp.GetPixel(x, y);
                        // 量化到每通道 16 级，合并相近颜色
                        int key = (c.R / 16) << 8 | (c.G / 16) << 4 | (c.B / 16);
                        counts.TryGetValue(key, out var bin);
                        counts[key] = (bin.Count + 1, bin.R + c.R, bin.G + c.G, bin.B + c.B);
                    }
                }

                var best = counts.OrderByDescending(kv => kv.Value.Count).First().Value;
                return System.Drawing.Color.FromArgb((int)(best.R / best.Count),
                    (int)(best.G / best.Count), (int)(best.B / best.Count));
            }
            catch
            {
                return System.Drawing.Color.White;
            }
        }

        /// <summary>
        /// 采样区域内像素，蓝色调占比超过阈值则认为是链接文字。
        /// GitHub 暗色主题链接色约 RGB(88,166,255)：B 很高、R 偏低。
        /// </summary>
        private static bool IsLikelyLinkColor(Bitmap bmp, RectangleF rect)
        {
            try
            {
                var roi = Rectangle.Round(rect);
                roi.Intersect(new Rectangle(0, 0, bmp.Width, bmp.Height));
                if (roi.Width < 4 || roi.Height < 4) return false;

                int total = 0, blue = 0;
                // 隔行隔列采样，减少开销
                for (int y = roi.Top; y < roi.Bottom; y += 2)
                {
                    for (int x = roi.Left; x < roi.Right; x += 2)
                    {
                        var c = bmp.GetPixel(x, y);
                        total++;
                        // 蓝色调：B 高、R 低、G 中等（GitHub 链接色 ~RGB(88,166,255)）
                        if (c.B > 180 && c.R < 140 && c.G > 90) blue++;
                    }
                }

                return total > 0 && (double)blue / total > 0.20;
            }
            catch
            {
                return false;
            }
        }

        protected virtual Bitmap PreProcess(Bitmap bitmap)
        {
            return bitmap;
        }
    }
}

