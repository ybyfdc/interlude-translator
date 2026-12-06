using System.Drawing;

namespace Translumo.Processing
{
    public enum SnapshotState { Idle, Recognizing, Translating, Showing, Withdrawn, Failed }
    public interface IProcessingService
    {
        event System.Action<SnapshotState> StateChanged;
        bool IsStarted { get; }

        void StartProcessing();

        void ProcessOnce(RectangleF captureArea, System.IntPtr sourceWindow = default);

        void StopProcessing();
    }
}
