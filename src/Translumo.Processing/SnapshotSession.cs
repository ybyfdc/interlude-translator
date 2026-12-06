using System;
using System.Threading;

namespace Translumo.Processing
{
    // A cancelled snapshot never becomes valid again, even if its network request finishes later.
    public sealed class SnapshotSession : IDisposable
    {
        private readonly CancellationTokenSource _source = new();
        private readonly object _gate = new();
        private bool _disposed;
        public CancellationToken Token { get; }
        public SnapshotSession() => Token = _source.Token;
        public void Cancel() { lock (_gate) { if (!_disposed) _source.Cancel(); } }
        public bool TryCancel()
        {
            lock (_gate)
            {
                if (_disposed || _source.IsCancellationRequested) return false;
                _source.Cancel();
                return true;
            }
        }
        public void Dispose() { lock (_gate) { if (!_disposed) { _source.Cancel(); _source.Dispose(); _disposed = true; } } }
    }
}
