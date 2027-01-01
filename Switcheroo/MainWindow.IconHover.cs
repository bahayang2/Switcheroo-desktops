using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ManagedWinapi.Windows;
using ScreenCursor = System.Windows.Forms.Cursor;

namespace Switcheroo
{
    public partial class MainWindow
    {
        private void InitializeIconHover()
        {
            // An external drag source owns mouse capture, so WPF MouseEnter alone misses it.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            var dwell = new Stopwatch();
            var previous = ScreenCursor.Position;
            AppWindowViewModel target = null;
            var window = new WindowInteropHelper(this);

            IsVisibleChanged += (_, _) =>
            {
                target = null;
                previous = ScreenCursor.Position;
                timer.IsEnabled = IsVisible;
            };
            PreviewMouseDown += (_, _) =>
            {
                target = null;
                previous = ScreenCursor.Position;
            };
            timer.Tick += (_, _) =>
            {
                var cursor = ScreenCursor.Position;
                bool moved = cursor != previous;
                if (target == null && !moved) return;
                if (Opacity == 0 || IsWindowActionOpen || Mouse.Captured != null ||
                    InputHitTest(PointFromScreen(new Point(cursor.X, cursor.Y))) is not Image
                        { Name: "AppIcon", DataContext: AppWindowViewModel { IsBeingClosed: false } row })
                {
                    target = null;
                    previous = cursor;
                    return;
                }

                // A transparent panel may not own the screen point until its first frame is painted.
                if (SystemWindow.FromPoint(cursor.X, cursor.Y)?.HWnd != window.Handle)
                {
                    target = null;
                    return;
                }

                previous = cursor;
                if (target != row)
                {
                    // Rebinding a row or opening the panel under a parked pointer isn't a gesture.
                    target = moved ? row : null;
                    dwell.Restart();
                }
                else if (dwell.Elapsed.TotalMilliseconds > 600)
                {
                    target = null;
                    if (row.IsOriginalWindowOpen)
                        SwitchToRow(row);
                }
            };
        }
    }
}
