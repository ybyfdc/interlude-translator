using System;
using Microsoft.Extensions.Logging;
using Translumo.Configuration;
using Translumo.Processing.Interfaces;

namespace Translumo.Services
{
    public class ScreenCapturerFactory : ICapturerFactory
    {
        private readonly ScreenCaptureConfiguration _configuration;
        private readonly ILogger _logger;

        public ScreenCapturerFactory(ScreenCaptureConfiguration configuration, ILogger<ScreenCapturerFactory> logger)
        {
            this._configuration = configuration;
            this._logger = logger;
        }

        public IScreenCapturer CreateCapturer(bool reliabilityPrioritize)
        {
            if (reliabilityPrioritize)
            {
                return (IScreenCapturer)TryCreateCapturer<BitBltScreenCapture>() ?? TryCreateCapturer<ScreenDXCapturer>();
            }
            else
            {
                // 优先 BitBlt：DXGI Output Duplication 在静态屏幕上 100ms 内拿不到新帧会反复失败，
                // 对静态文档/网页翻译不友好。BitBlt 不依赖显卡帧，任何屏幕都能截。
                return (IScreenCapturer)TryCreateCapturer<BitBltScreenCapture>() ?? TryCreateCapturer<ScreenDXCapturer>();
            }
        }

        private TCapturer TryCreateCapturer<TCapturer>()
            where TCapturer: IScreenCapturer
        {
            TCapturer capturer = default;
            try
            {
                capturer = (TCapturer)Activator.CreateInstance(typeof(TCapturer), _configuration);
                capturer.Initialize();

                return capturer;
            }
            catch (Exception e)
            {
                _logger.LogWarning(e, $"Failed to create {typeof(TCapturer)}. Another capturer will be used.");
                capturer?.Dispose();
            }

            return default;
        }
    }
}
