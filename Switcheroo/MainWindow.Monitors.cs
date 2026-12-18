using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Interop;
using System.Windows.Threading;
using Switcheroo.Core;

namespace Switcheroo
{
    public partial class MainWindow
    {
        private IReadOnlyList<WindowMonitor> _monitors = Array.Empty<WindowMonitor>();

        private void PopulateWindowMonitors(MonitorInfo cursor)
        {
            _monitors = WindowMonitor.Capture(cursor);
            foreach (var row in _unfilteredWindowList)
                WindowMonitor.Assign(row, _monitors);
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source.AddHook(OnDisplayChange);
        }

        private IntPtr OnDisplayChange(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_DISPLAYCHANGE = 0x007E;
            if (message == WM_DISPLAYCHANGE && IsVisible)
            {
                // Let Windows finish updating the display layout before querying Screen.
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    if (!IsVisible) return;
                    FilterPopup.IsOpen = false;
                    if (!WindowMonitor.Capture(_currentMonitor).Any(m => m.IsCurrent))
                        _currentMonitor = MonitorHelper.GetMonitorFromCursor();
                    LoadData(InitialFocus.NextItem, _currentMonitor);
                }));
            }
            return IntPtr.Zero;
        }
    }
}
