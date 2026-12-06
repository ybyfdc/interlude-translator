using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows;
using System.Windows.Threading;
using Translumo.Processing.Interfaces;
using Translumo.Processing.Overlay;

namespace Translumo.Services
{
    public class OverlayRenderer : IOverlayRenderer
    {
        private readonly Dispatcher _dispatcher = Application.Current.Dispatcher;
        private ReplaceOverlayWindow _window;
        private DispatcherTimer _foregroundTimer;

        private void OnUI(Action action)
        {
            if (!_dispatcher.HasShutdownStarted) _dispatcher.Invoke(action);
        }

        public void BeginSnapshot(RectangleF area, Action invalidate, Func<bool> isCurrent, IntPtr sourceWindow = default) => OnUI(() =>
        {
            if (!isCurrent()) return;
            StopForegroundTracking();
            if (sourceWindow == IntPtr.Zero) return;

            _foregroundTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _foregroundTimer.Tick += (_, _) =>
            {
                if (!isCurrent())
                {
                    StopForegroundTracking();
                    return;
                }

                var foreground = CaptureWindowContext.GetExternalForeground();
                if (foreground == IntPtr.Zero || foreground == sourceWindow) return;
                StopForegroundTracking();
                invalidate();
            };
            _foregroundTimer.Start();
        });

        public void Render(IEnumerable<OverlayBlock> blocks, Func<bool> isCurrent) => OnUI(() =>
        {
            // Validation must happen inside the queued UI operation, not on the worker thread.
            if (!isCurrent()) return;
            if (_window == null)
            {
                var window = new ReplaceOverlayWindow();
                try { window.Show(); }
                catch { window.Close(); throw; }
                _window = window;
            }
            _window.UpdateBlocks(blocks);
        });

        private void StopForegroundTracking()
        {
            _foregroundTimer?.Stop();
            _foregroundTimer = null;
        }

        public void Clear(Func<bool> isCurrent = null) => OnUI(() =>
        {
            if (isCurrent != null && !isCurrent()) return;
            StopForegroundTracking();
            _window?.ClearBlocks();
        });
    }
}
