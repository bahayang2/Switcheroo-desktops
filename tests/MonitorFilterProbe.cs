using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Switcheroo;
using Switcheroo.Core;

internal static class MonitorFilterProbe
{
    internal static int Run()
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags shared = BindingFlags.Static | BindingFlags.NonPublic;
        var monitor = ProbeProgram.AppAssembly.GetType("Switcheroo.WindowMonitor", true);
        var query = ProbeProgram.AppAssembly.GetType("Switcheroo.WindowSearchQuery", true);
        var matches = query.GetMethod("Matches", instance);
        var assign = monitor.GetMethod("Assign", shared);
        var set = typeof(AppWindowViewModel).GetMethod("SetMonitor", instance);
        using var fixture = new Form { Text = "Monitor fixture", StartPosition = FormStartPosition.Manual };
        fixture.Bounds = new Rectangle(Screen.PrimaryScreen.WorkingArea.Location, new Size(240, 120));
        fixture.Show();
        var row = new AppWindowViewModel(new AppWindow(fixture.Handle));
        object Parse(string text) => Activator.CreateInstance(query, instance, null, new object[] { text }, null);
            bool Matches(object parsed) => (bool)matches.Invoke(parsed, new object[] { row, null, 2, null });
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        var left = new Rectangle(-2560, -400, 2560, 1440);
        var right = new Rectangle(0, 0, 1920, 1080);
        var cursor = new MonitorInfo
        {
            MonitorArea = new MonitorRectangle { Left = left.Left, Top = left.Top, Right = 0, Bottom = left.Bottom },
            DpiScale = 1.5
        };
        Array Layout(params (Rectangle, bool)[] screens) =>
            (Array)monitor.GetMethod("NumberScreens", shared).Invoke(null, new object[] { screens, cursor });
        void Select(Array layout, int index) => set.Invoke(row, new object[] { layout.GetValue(index), layout.Length > 1 });

        var pair = Layout((right, true), (left, false));
        Select(pair, 0);
        var saved = Parse("monitor:2");
        var combined = Parse("fixture MONITOR:\"Current\" monitor:1 desktop:2");
        Check(row.MonitorLabel == "1" && Matches(combined) &&
            (string)query.GetProperty("Text", instance).GetValue(combined) == "fixture",
            "Mixed-DPI cursor, monitor ordering or combined search failed");
        Check(!Matches(saved) && !Matches(Parse("monitor:primary")) && !Matches(Parse("monitor:0")),
            "Nonmatching monitor leaked");
        Select(pair, 1);
        Check(row.MonitorLabel == "2" && Matches(saved) && Matches(Parse("monitor:PRIMARY")) &&
            !Matches(combined), "Primary monitor failed");
        Select(Layout((right, true)), 0);
        Check(row.MonitorLabel == null && !Matches(saved) && Matches(Parse("monitor:1")),
            "Single display badge or disconnected saved monitor failed");
        Select(Layout((left, false), (right, true)), 1);
        Check(Matches(saved), "Reordered enumeration broke saved search");

        var physical = (Array)monitor.GetMethod("Capture", shared).Invoke(null,
            new object[] { MonitorHelper.GetMonitorFromCursor() });
        int number = Array.FindIndex(Screen.AllScreens.OrderBy(s => s.Bounds.Left)
            .ThenBy(s => s.Bounds.Top).ToArray(), s => s.Primary) + 1;
        foreach (var state in new[] { FormWindowState.Normal, FormWindowState.Maximized, FormWindowState.Minimized })
        {
            fixture.WindowState = state;
            row = new AppWindowViewModel(new AppWindow(fixture.Handle));
            assign.Invoke(null, new object[] { row, physical });
            Check(Matches(Parse($"monitor:{number} is:minimized")) == (state == FormWindowState.Minimized) &&
                Matches(Parse($"monitor:{number} is:restored")) == (state != FormWindowState.Minimized) &&
                fixture.WindowState == state, $"State filter should preserve {state}");
            Check(Matches(Parse($"monitor:{number} monitor:primary")) &&
                row.MonitorLabel == (physical.Length > 1 ? number.ToString() : null),
                $"Physical {state} fixture mapped incorrectly: expected #{number} at {Screen.PrimaryScreen.Bounds}, " +
                $"got #{row.MonitorLabel} at {Screen.FromHandle(fixture.Handle).Bounds}, fixture {fixture.Bounds}, " +
                $"primary filter={Matches(Parse("monitor:primary"))}, screens={physical.Length}");
        }
        Console.WriteLine($"PASS: simulated monitor layouts and normal/minimized fixture on {physical.Length} display(s)");
        return 0;
    }
}
