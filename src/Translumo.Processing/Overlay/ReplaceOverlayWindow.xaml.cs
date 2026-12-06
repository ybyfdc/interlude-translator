using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Translumo.Processing.Overlay
{
    public partial class ReplaceOverlayWindow : Window
    {
        [DllImport("user32.dll")]
        private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
        private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

        public ReplaceOverlayWindow()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            SourceInitialized += OnSourceInitialized;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            // 让这个盖字窗对截屏/录屏不可见：
            // 否则下一轮 OCR 会把自己盖上去的中文白框重新识别进去，越循环越乱。
            var hWnd = new WindowInteropHelper(this).Handle;
            SetWindowLong(hWnd, -20, GetWindowLong(hWnd, -20) | 0x20 | 0x08000000 | 0x80);
            if (!SetWindowDisplayAffinity(hWnd, WDA_EXCLUDEFROMCAPTURE))
                throw new InvalidOperationException("系统无法将翻译层从截图中排除，本次覆盖已取消。");
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            // 覆盖整个虚拟屏幕（WPF 的 DIP 坐标，与多屏/副屏左上角匹配）
            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;
        }

        /// <summary>
        /// 用给定的盖字块重绘整屏。传入空集合即清空。
        /// </summary>
        public void UpdateBlocks(IEnumerable<OverlayBlock> blocks)
        {
            RootCanvas.Children.Clear();
            if (blocks == null)
            {
                return;
            }

            // 物理像素 -> WPF DIP 的缩放比。
            // 用 VisualTreeHelper.GetDpi，窗口刚 Show 也能拿到；
            // 旧代码用 PresentationSource.FromVisual 在首次绘制时还是 null，会退化成 1.0，导致 150% 缩放下框体偏位。
            var dpi = VisualTreeHelper.GetDpi(this);
            double dpiX = dpi.DpiScaleX;
            double dpiY = dpi.DpiScaleY;
            if (dpiX <= 0) dpiX = 1.0;
            if (dpiY <= 0) dpiY = 1.0;
            System.Diagnostics.Debug.WriteLine($"[OverlayWin] dpi={dpiX}/{dpiY}");

            var visibleBlocks = blocks.Where(block => block != null &&
                block.ScreenRect.Width > 0 && block.ScreenRect.Height > 0).ToArray();
            // Erase all original glyphs before drawing any translations. An adjacent
            // cover must never paint over a translation already drawn in this pass.
            foreach (var block in visibleBlocks)
            {
                var rect = block.CoverRect.Width > 0 && block.CoverRect.Height > 0
                    ? block.CoverRect : block.ScreenRect;
                var origin = PointFromScreen(new Point(rect.X, rect.Y));
                var cover = new Rectangle
                {
                    Width = rect.Width / dpiX,
                    Height = rect.Height / dpiY,
                    Fill = OverlayTextLayout.BackgroundBrush(block)
                };
                Canvas.SetLeft(cover, origin.X);
                Canvas.SetTop(cover, origin.Y);
                RootCanvas.Children.Add(cover);
            }
            var layouts = OverlayTextLayout.MeasureBatch(visibleBlocks, dpiX, dpiY, dpi.PixelsPerDip);
            for (int index = 0; index < visibleBlocks.Length; index++)
            {
                var block = visibleBlocks[index];
                var origin = PointFromScreen(new Point(block.ScreenRect.X, block.ScreenRect.Y));
                var text = OverlayTextLayout.CreateElement(layouts[index]);
                Canvas.SetLeft(text, origin.X);
                Canvas.SetTop(text, origin.Y);
                RootCanvas.Children.Add(text);
            }
        }

        public void ClearBlocks()
        {
            RootCanvas.Children.Clear();
        }
    }
}
