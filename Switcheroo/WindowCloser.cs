using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Switcheroo
{
    public class WindowCloser : IDisposable
    {
        private volatile bool _isDisposed;

        private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(125);
        private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(3);

        public async Task<bool> TryCloseAsync(AppWindowViewModel window)
        {
            if (_isDisposed || window.IsBeingClosed) return false;
            window.IsBeingClosed = true;
            try
            {
                // A stale row is already gone. Never send its request to a replacement window.
                if (!window.IsOriginalWindowOpen) return true;
                window.AppWindow.Close();
                var elapsed = Stopwatch.StartNew();
                while (!_isDisposed && window.IsOriginalWindowOpen)
                {
                    if (elapsed.Elapsed >= CloseTimeout) return false;
                    await Task.Delay(CheckInterval);
                }

                return !_isDisposed;
            }
            finally
            {
                window.IsBeingClosed = false;
            }
        }

        public void Dispose()
        {
            _isDisposed = true;
        }
    }
}
