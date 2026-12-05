using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Switcheroo;
using Switcheroo.Core;

internal static class DesktopParityProbe
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static int Run(bool crossDesktop)
    {
        var desktops = new VirtualDesktopManager().GetDesktops().Where(d => d.Id != Guid.Empty).ToArray();
        if (crossDesktop && desktops.Length < 2)
        {
            Console.Error.WriteLine($"INCONCLUSIVE: DESKTOP_COUNT={desktops.Length}; need two existing Windows virtual desktops.");
            return 3;
        }

        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Theme.Apply();
        var first = new Window { Title = "Switcheroo probe fixture A", Width = 300, Height = 120, ShowActivated = false };
        var second = new Window { Title = "Switcheroo probe fixture B", Width = 300, Height = 120, ShowActivated = false };
        try
        {
            first.Show();
            second.Show();
            var firstHwnd = new WindowInteropHelper(first).Handle;
            var secondHwnd = new WindowInteropHelper(second).Handle;
            var origin = Guid.Empty;
            var destination = Guid.Empty;
            if (desktops.Length > 0)
            {
                var clsid = new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A");
                var manager = (FixtureVirtualDesktopManager)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid, true));
                manager.GetWindowDesktopId(firstHwnd, out origin);
                if (!desktops.Any(d => d.Id == origin))
                    throw new InvalidOperationException("The probe's active desktop is not in the production desktop list.");
                destination = crossDesktop ? desktops.First(d => d.Id != origin).Id : origin;
                if (crossDesktop)
                    manager.MoveWindowToDesktop(secondHwnd, in destination);
            }

            var panel = new MainWindow();
            app.MainWindow = panel;
            ProbeProgram.ShowPanel(panel);
            VerifyPlacement(panel, firstHwnd, origin);
            VerifyPlacement(panel, secondHwnd, destination);
            Console.WriteLine($"PASS: DESKTOP_COUNT={desktops.Length}; both owned windows are in their respective WPF columns.");
            if (!WaitForForeground(panel))
                return 3;
            SwitchTo(panel, second, destination);
            ProbeProgram.ShowPanel(panel);
            if (!WaitForForeground(panel))
                return 3;
            SwitchTo(panel, first, origin);
            return 0;
        }
        finally
        {
            second.Close();
            first.Close();
            app.Shutdown();
        }
    }

    private static bool WaitForForeground(Window panel)
    {
        var panelHandle = new WindowInteropHelper(panel).Handle;
        if (GetForegroundWindow() == panelHandle)
            return true;

        Console.WriteLine("Click the Switcheroo test panel to give it the foreground; waiting up to 15 seconds.");
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        timer.Tick += (_, _) => frame.Continue = false;
        EventHandler activated = (_, _) => frame.Continue = false;
        panel.Activated += activated;
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally
        {
            timer.Stop();
            panel.Activated -= activated;
        }
        if (GetForegroundWindow() == panelHandle)
            return true;
        Console.Error.WriteLine("INCONCLUSIVE: Windows did not give the test panel foreground before the switch command.");
        return false;
    }

    private static (ListBox List, object Row, int Index) VerifyPlacement(MainWindow panel, IntPtr hwnd, Guid expectedDesktop)
    {
        var columns = ((IEnumerable)typeof(MainWindow).GetField("_desktopColumns", Hidden).GetValue(panel)).Cast<object>();
        var matches = columns.SelectMany((column, index) =>
        {
            var type = column.GetType();
            var desktop = (VirtualDesktop)type.GetProperty("Desktop").GetValue(column);
            var list = (ListBox)type.GetProperty("ListBox").GetValue(column);
            return list.Items.OfType<AppWindowViewModel>().Where(row => row.HWnd == hwnd)
                .Select(row => (Desktop: desktop.Id, List: list, Row: (object)row, Index: index));
        }).ToArray();
        if (matches.Length != 1 || matches[0].Desktop != expectedDesktop)
            throw new InvalidOperationException("An owned window did not appear exactly once on its desktop's column.");
        return (matches[0].List, matches[0].Row, matches[0].Index);
    }

    private static void SwitchTo(MainWindow panel, Window fixture, Guid desktop)
    {
        var hwnd = new WindowInteropHelper(fixture).Handle;
        var (list, row, index) = VerifyPlacement(panel, hwnd, desktop);
        list.SelectedItems.Clear();
        list.SelectedItem = row;
        var focus = Enum.Parse(typeof(MainWindow).GetNestedType("InitialFocus", BindingFlags.NonPublic), "NextItem");
        typeof(MainWindow).GetMethod("SetActiveColumn", Hidden)
            .Invoke(panel, new[] { (object)index, focus, false });
        var panelHandle = new WindowInteropHelper(panel).Handle;
        var foregroundBefore = GetForegroundWindow();
        var switched = false;
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (_, _) => frame.Continue = false;
        EventHandler onActivate = (_, _) =>
        {
            switched = true;
            if (!panel.IsVisible)
                frame.Continue = false;
        };
        DependencyPropertyChangedEventHandler onVisibility = (_, _) =>
        {
            if (switched && !panel.IsVisible)
                frame.Continue = false;
        };
        fixture.Activated += onActivate;
        panel.IsVisibleChanged += onVisibility;
        timer.Start();
        try
        {
            MainWindow.SwitchToWindowCommand.Execute(null, panel);
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            timer.Stop();
            fixture.Activated -= onActivate;
            panel.IsVisibleChanged -= onVisibility;
        }
        var foreground = GetForegroundWindow();
        if (!switched || foreground != hwnd || panel.IsVisible)
            throw new InvalidOperationException(
                $"Switch did not foreground the owned test window and dismiss the panel: activated={switched}, " +
                $"foregroundBefore=0x{foregroundBefore:X}, panel=0x{panelHandle:X}, " +
                $"foreground=0x{foreground:X}, target=0x{hwnd:X}, visible={panel.IsVisible}, " +
                $"selected=0x{(list.SelectedItem as AppWindowViewModel)?.HWnd:X}.");
        Console.WriteLine("PASS: panel switched to " + fixture.Title + " and dismissed.");
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();

    [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface FixtureVirtualDesktopManager
    {
        void IsWindowOnCurrentVirtualDesktop(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] out bool isCurrent);
        void GetWindowDesktopId(IntPtr hwnd, out Guid desktopId);
        void MoveWindowToDesktop(IntPtr hwnd, in Guid desktopId);
    }
}
