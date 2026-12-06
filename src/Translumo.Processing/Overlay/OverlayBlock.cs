using System.Drawing;
using System.Windows.Media;

namespace Translumo.Processing.Overlay
{
    /// <summary>
    /// 一块盖字渲染信息：在屏幕物理像素坐标矩形上，用背景色盖住原文并写中文译文。
    /// </summary>
    public class OverlayBlock
    {
        /// <summary>屏幕绝对坐标（物理像素），由截图坐标加框选区域偏移得到。</summary>
        public RectangleF ScreenRect { get; set; }

        /// <summary>原文字形的擦除区域；未指定时兼容使用 ScreenRect。</summary>
        public RectangleF CoverRect { get; set; }

        /// <summary>原文字形高度（物理像素），不受安全排版区域扩展影响。</summary>
        public float SourceTextHeight { get; set; }
        public string SourceText { get; set; }
        public int SourceLineCount { get; set; } = 1;
        public bool RightToLeft { get; set; }
        public byte[] BackgroundPatch { get; set; }

        /// <summary>紧凑的界面按钮或标签，优先单行、必要时最多两行。</summary>
        public bool IsCompact { get; set; }

        /// <summary>要盖在原文位置上的中文译文。</summary>
        public string Translation { get; set; }

        /// <summary>盖字矩形的填充色（采样自原文背景，用于盖住原文）。</summary>
        public System.Windows.Media.Color Background { get; set; }

        /// <summary>译文文字颜色。普通文字按背景明暗自动选黑/白；链接用蓝色。</summary>
        public System.Windows.Media.Color TextColor { get; set; }
    }
}
