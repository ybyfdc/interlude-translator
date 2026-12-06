using System;
using System.Drawing;

namespace Translumo.Processing.Interfaces
{
    public interface IScreenCapturer : IDisposable
    {
        int CaptureAttempts { get; set; }

        /// <summary>
        /// 当前截取区域在虚拟屏幕上的绝对坐标。
        /// 截图字节的坐标原点即此区域左上角，可用它把相对截图的坐标换算成屏幕坐标。
        /// </summary>
        RectangleF CaptureArea { get; }

        void Initialize();
        byte[] CaptureScreen();
        byte[] CaptureScreen(RectangleF captureArea);
    }
}
