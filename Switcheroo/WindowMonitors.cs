using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Switcheroo.Core;

namespace Switcheroo
{
    internal sealed record WindowMonitor(int Number, Rectangle Bounds, bool IsCurrent, bool IsPrimary)
    {
        private string DeviceName { get; init; }

        // Saved searches describe positions in the current layout, never transient device names.
        internal static WindowMonitor[] NumberScreens(IEnumerable<(Rectangle Bounds, bool Primary)> screens,
            MonitorInfo cursor)
        {
            var area = cursor?.MonitorArea;
            return screens.OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top)
                .Select((s, i) => new WindowMonitor(i + 1, s.Bounds,
                    area != null && s.Bounds.Contains(area.Left, area.Top), s.Primary))
                .ToArray();
        }

        internal static WindowMonitor[] Capture(MonitorInfo cursor)
        {
            var screens = Screen.AllScreens;
            return NumberScreens(screens.Select(s => (s.Bounds, s.Primary)), cursor)
                .Select(m => m with { DeviceName = screens.First(s => s.Bounds == m.Bounds).DeviceName })
                .ToArray();
        }

        internal static void Assign(AppWindowViewModel row, IReadOnlyList<WindowMonitor> monitors)
        {
            // The window and the cached layout can report different DPI-scaled bounds.
            // Device names identify the same display within this snapshot, never across saves.
            var device = Screen.FromHandle(row.HWnd).DeviceName;
            row.SetMonitor(monitors.FirstOrDefault(m => m.DeviceName == device), monitors.Count > 1);
        }
    }
}
