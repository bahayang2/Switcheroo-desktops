using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ManagedWinapi.Hooks;
using Switcheroo;
using Keys = System.Windows.Forms.Keys;

internal static class AltTabForegroundProbe
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static int Run()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Theme.Apply();
        var panel = new MainWindow();
        app.MainWindow = panel;
        var source = Fixture("Switcheroo probe A — start here", 0,
            "Click this window. Hold left Alt and tap Tab until B is selected. Release Alt to switch.");
        var target = Fixture("Switcheroo probe B — target", 365,
            "Return to probe A before starting the Alt+Tab check.");
        var panelInterop = new WindowInteropHelper(panel);
        var panelType = typeof(MainWindow);
        var hook = (AltTabHook)panelType.GetField("_altTabHook", Hidden).GetValue(panel);
        var handlePressed = panelType.GetMethod("AltTabPressed", Hidden)
            .CreateDelegate<AltTabHookEventHandler>(panel);
        IntPtr sourceHandle = IntPtr.Zero, targetHandle = IntPtr.Zero;
        bool intercepted = false, panelForeground = false, acceptedRelease = false;
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        using var observer = new LowLevelKeyboardHook();
        observer.MessageIntercepted += ObserveRelease;

        // Route the installed production hook only while the probe owns the
        // foreground. Do not consume Alt+Tab over unrelated applications.
        hook.Pressed -= handlePressed;
        hook.Pressed += ObservePress;
        panel.Activated += (_, _) =>
            panel.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(CheckPanelForeground));
        panel.IsVisibleChanged += (_, _) => CheckSwitch();
        target.Activated += (_, _) => CheckSwitch();
        timeout.Tick += (_, _) =>
        {
            if (acceptedRelease)
                Finish(2, "FAIL: releasing Alt on the selected fixture did not foreground B and dismiss the panel.");
            else if (intercepted && !panelForeground)
                Finish(2, "FAIL: the Alt+Tab hook handled the shortcut from A but the panel never reached the foreground.");
            else
                Finish(3, "INCONCLUSIVE: no complete Alt+Tab gesture from A to the selected fixture B.");
        };
        try
        {
            source.Show();
            target.Show();
            sourceHandle = new WindowInteropHelper(source).Handle;
            targetHandle = new WindowInteropHelper(target).Handle;
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            if (panel.IsVisible || sourceHandle == IntPtr.Zero || targetHandle == IntPtr.Zero)
                throw new InvalidOperationException("Expected a hidden panel and two visible fixture windows.");
            ProbeProgram.LimitAltTab(hook, sourceHandle, panelInterop.EnsureHandle());
            ProbeProgram.Settings["AutoSwitch"] = true;
            ProbeProgram.Settings["AltTabHook"] = true;
            observer.StartHook();
            Console.WriteLine("READY: click probe A; hold left Alt, tap Tab until B is selected, then release Alt. Timeout: 45 seconds.");
            timeout.Start();
            return app.Run();
        }
        finally
        {
            timeout.Stop();
            ProbeProgram.Settings["AltTabHook"] = false;
            hook.Pressed -= ObservePress;
            hook.Dispose();
            app.Shutdown();
        }

        void ObservePress(object sender, AltTabHookEventArgs args)
        {
            var foreground = GetForegroundWindow();
            if (foreground != sourceHandle && foreground != panelInterop.Handle)
                return;
            if (foreground == IntPtr.Zero)
                return;
            bool startedFromHiddenPanel = foreground == sourceHandle && !panel.IsVisible;
            handlePressed(sender, args);
            if (startedFromHiddenPanel && args.Handled)
            {
                // The native release fallback can commit without a WPF event; keep only owned targets.
                foreach (ListBox list in (IList)panelType.GetField("_visibleListBoxes", Hidden).GetValue(panel))
                {
                    var previous = list.SelectedItem as AppWindowViewModel;
                    var fixtures = list.Items.OfType<AppWindowViewModel>()
                        .Where(row => row.HWnd == sourceHandle || row.HWnd == targetHandle).ToArray();
                    list.ItemsSource = fixtures;
                    list.SelectedItem = fixtures.Contains(previous) ? previous : fixtures.FirstOrDefault();
                }
                intercepted = true;
                CheckPanelForeground();
            }
        }

        void CheckPanelForeground()
        {
            if (!panelForeground && intercepted && panel.IsVisible && panel.Opacity == 1
                && GetForegroundWindow() == panelInterop.Handle)
            {
                panelForeground = true;
                Console.WriteLine("PASS: physical Alt+Tab from A showed and foregrounded the production panel.");
            }
        }

        void ObserveRelease(LowLevelMessage message, ref bool handled)
        {
            if (message is not LowLevelKeyboardMessage key || key.VirtualKeyCode != (int)Keys.LMenu ||
                key.KeyboardEventFlags == 0 || GetForegroundWindow() != panelInterop.Handle)
                return;
            CheckPanelForeground();
            var lists = (IList)panelType.GetField("_visibleListBoxes", Hidden).GetValue(panel);
            int index = (int)panelType.GetField("_activeColumnIndex", Hidden).GetValue(panel);
            var list = index >= 0 && index < lists.Count ? (ListBox)lists[index] : null;
            acceptedRelease = panelForeground && list?.SelectedItems.Count == 1 &&
                list.SelectedItem is AppWindowViewModel row && row.HWnd == targetHandle;
        }

        void CheckSwitch()
        {
            if (acceptedRelease && !panel.IsVisible && GetForegroundWindow() == targetHandle)
                Finish(0, "PASS: releasing left Alt applied the production selection, foregrounded B, and hid the panel.");
        }

        void Finish(int code, string message)
        {
            timeout.Stop();
            ProbeProgram.Settings["AltTabHook"] = false;
            Console.WriteLine(message);
            app.Shutdown(code);
        }
    }

    private static Window Fixture(string title, int offset, string instructions)
    {
        var workArea = SystemParameters.WorkArea;
        return new Window
        {
            Title = title,
            Width = 340,
            Height = 125,
            Left = workArea.Left + 25 + offset,
            Top = workArea.Top + 25,
            ShowActivated = false,
            Content = new TextBlock { Text = instructions, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) }
        };
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();
}
