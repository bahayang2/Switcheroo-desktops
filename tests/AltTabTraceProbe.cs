using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ManagedWinapi.Accessibility;
using ManagedWinapi.Hooks;
using Switcheroo;
using Switcheroo.Core;
using Keys = System.Windows.Forms.Keys;

internal static class AltTabTraceProbe
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static int Run()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Theme.Apply();
        var panel = new MainWindow();
        app.MainWindow = panel;
        var hwnd = new WindowInteropHelper(panel);
        var type = typeof(MainWindow);
        var hook = (AltTabHook)type.GetField("_altTabHook", Hidden).GetValue(panel);
        var auto = type.GetField("_altTabAutoSwitch", Hidden);
        var digit = type.GetField("_shortcutAttempted", Hidden);
        var selected = type.GetMethod("GetSelectedWindowHandle", Hidden);
        var lists = type.GetField("_visibleListBoxes", Hidden);
        var activeColumn = type.GetField("_activeColumnIndex", Hidden);
        var popup = typeof(AppWindow).GetMethod("GetLastActiveVisiblePopup", Hidden);
        var clock = Stopwatch.StartNew();
        var trace = new List<string>(128);
        IntPtr source = IntPtr.Zero, lastTabSelection = IntPtr.Zero;
        IntPtr releaseSelection = IntPtr.Zero, releasePopup = IntPtr.Zero;
        using var observer = new LowLevelKeyboardHook();
        using var foreground = new AccessibleEventListener
        {
            MinimalEventType = AccessibleEventType.EVENT_SYSTEM_FOREGROUND,
            MaximalEventType = AccessibleEventType.EVENT_SYSTEM_FOREGROUND
        };
        var settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };

        void Record(string message)
        {
            if (trace.Count < 256)
                trace.Add($"{clock.ElapsedMilliseconds,5} ms {message}");
        }

        string State() => $"visible={panel.IsVisible} foreground={GetForegroundWindow() == hwnd.Handle} " +
            $"wpfFocus={panel.IsKeyboardFocusWithin} auto={(bool)auto.GetValue(panel)} digit={(bool)digit.GetValue(panel)}";

        string ForegroundRole(IntPtr handle) => handle == IntPtr.Zero ? "none" :
            handle == hwnd.Handle ? "panel" : handle == releaseSelection ? "selected" :
            handle == releasePopup ? "selected-popup" : handle == source ? "source" : "other";

        settle.Tick += (_, _) =>
        {
            settle.Stop();
            Record($"release+300ms foregroundRole={ForegroundRole(GetForegroundWindow())} {State()}");
        };
        foreground.EventOccurred += (_, e) =>
        {
            if (settle.IsEnabled)
                Record($"foreground-event role={ForegroundRole(e.HWnd)}");
        };

        observer.MessageIntercepted += (LowLevelMessage message, ref bool _) =>
        {
            if (message is not LowLevelKeyboardMessage keyboard)
                return;
            var key = (Keys)keyboard.VirtualKeyCode;
            bool altContext = (keyboard.Flags & 0x20) != 0;
            bool keyUp = keyboard.KeyboardEventFlags != 0;
            if (key == Keys.Tab && !keyUp && altContext && !panel.IsVisible)
            {
                settle.Stop();
                source = GetForegroundWindow();
                lastTabSelection = releaseSelection = releasePopup = IntPtr.Zero;
            }
            if (key is Keys.LMenu or Keys.RMenu or Keys.Menu || (key == Keys.Tab && (altContext || panel.IsVisible)))
                Record($"native {key} {(keyUp ? "up" : "down")} altContext={altContext} {State()}");
            if (key != Keys.LMenu || !keyUp || !panel.IsVisible || lastTabSelection == IntPtr.Zero)
                return;

            releaseSelection = (IntPtr)selected.Invoke(panel, null);
            var columns = (IList)lists.GetValue(panel);
            int index = (int)activeColumn.GetValue(panel);
            int count = index >= 0 && index < columns.Count ? ((ListBox)columns[index]).SelectedItems.Count : 0;
            releasePopup = releaseSelection == IntPtr.Zero ? IntPtr.Zero :
                (IntPtr)popup.Invoke(new AppWindow(releaseSelection), null);
            Record($"release selectionCount={count} sameAsLastTab={releaseSelection == lastTabSelection} " +
                $"selectedIsSource={releaseSelection != IntPtr.Zero && releaseSelection == source} " +
                $"selectedIsMinimized={IsIconic(releaseSelection)} popupDiffers={releasePopup != IntPtr.Zero && releasePopup != releaseSelection} " +
                $"foregroundRole={ForegroundRole(GetForegroundWindow())}");
            settle.Stop();
            settle.Start();
        };
        hook.Pressed += (_, args) =>
        {
            if (args.Handled)
                lastTabSelection = (IntPtr)selected.Invoke(panel, null);
            Record($"tab-hook accepted={args.Handled} ctrl={args.CtrlDown} shift={args.ShiftDown} " +
                $"selected={lastTabSelection != IntPtr.Zero} {State()}");
        };
        panel.IsVisibleChanged += (_, _) => Record($"visibility {State()} foregroundRole={ForegroundRole(GetForegroundWindow())}");
        panel.Activated += (_, _) => Record($"activated {State()}");
        panel.Deactivated += (_, _) => Record($"deactivated {State()}");
        foreach (var evt in new[] { Keyboard.PreviewKeyUpEvent, Keyboard.KeyUpEvent })
        {
            panel.AddHandler(evt, new KeyEventHandler((_, args) =>
            {
                var key = args.Key == Key.System ? args.SystemKey : args.Key;
                if (key is Key.LeftAlt or Key.RightAlt or Key.Tab)
                    Record($"wpf {evt.Name} {key} handled={args.Handled} modifiers={Keyboard.Modifiers} {State()}");
            }), true);
        }

        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(35) };
        timeout.Tick += (_, _) => app.Shutdown();
        app.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                observer.StartHook();
                foreground.Enabled = true;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"Unable to start the native observer: {error.Message}");
                app.Shutdown(2);
                return;
            }
            timeout.Start();
            var settings = ProbeProgram.Settings;
            Console.WriteLine($"READY: AltTabHook={settings["AltTabHook"]} AutoSwitch={settings["AutoSwitch"]} " +
                $"TwoColumnLayout={settings["TwoColumnLayout"]}. Reproduce now; trace ends in 35 seconds.");
        }, DispatcherPriority.ApplicationIdle);
        try { return app.Run(); }
        finally
        {
            timeout.Stop();
            settle.Stop();
            Console.WriteLine("--- Alt+Tab trace (no titles or application names) ---");
            foreach (var entry in trace)
                Console.WriteLine(entry);
            Console.WriteLine($"TRACE_EVENTS={trace.Count}");
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsIconic(IntPtr window);
}
