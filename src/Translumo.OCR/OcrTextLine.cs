using System.Drawing;

namespace Translumo.OCR
{
    /// <summary>
    /// 一行 OCR 识别结果：文字内容 + 该行在截图中的位置框。
    /// BoundingRect 为相对截图左上角(0,0)的像素坐标；为空框(RectangleF.Empty)表示未知位置。
    /// </summary>
    public class OcrTextLine
    {
        public string Text { get; set; }

        public RectangleF BoundingRect { get; set; }

        /// <summary>
        /// Safe text area inside a detected control, in screenshot pixels. The original
        /// glyph bounds remain in BoundingRect. Null means no enclosing control was found.
        /// </summary>
        public RectangleF? LayoutRect { get; set; }

        /// <summary>Single-line control label whose translation should fit its control.</summary>
        public bool IsCompact { get; set; }
        public float SourceTextHeight { get; set; }
        public int SourceLineCount { get; set; } = 1;
        public RectangleF[] SourceRects { get; set; }
        public byte[] BackgroundPatch { get; set; }
        public Color ForegroundColor { get; set; }

        /// <summary>
        /// 该行是否为网页链接（蓝色文字）。链接也翻译盖字，但译文文字用蓝色。
        /// </summary>
        public bool IsLink { get; set; }

        /// <summary>
        /// 采样自该行区域的原文背景色（区域内多数票颜色）。
        /// </summary>
        public System.Drawing.Color BackgroundColor { get; set; }
    }
}
