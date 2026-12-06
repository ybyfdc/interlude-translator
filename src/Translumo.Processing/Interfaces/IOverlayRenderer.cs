using System;
using System.Collections.Generic;
using System.Drawing;
using Translumo.Processing.Overlay;

namespace Translumo.Processing.Interfaces
{
    /// <summary>
    /// 盖字渲染器：后台处理线程把"屏幕矩形 + 译文"推给 UI 线程上的透明盖字窗。
    /// </summary>
    public interface IOverlayRenderer
    {
        /// <summary>用给定的盖字块重绘全屏；传入空集合即清空。</summary>
        void BeginSnapshot(RectangleF area, Action invalidate, Func<bool> isCurrent, IntPtr sourceWindow = default);
        void Render(IEnumerable<OverlayBlock> blocks, Func<bool> isCurrent);

        /// <summary>清空所有盖字块。</summary>
        void Clear(Func<bool> isCurrent = null);
    }
}
