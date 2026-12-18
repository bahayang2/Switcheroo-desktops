using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ManagedWinapi.Hooks;
using ManagedWinapi.Windows;
using Switcheroo;
using Switcheroo.Core;
using Keys = System.Windows.Forms.Keys;

internal static class SameAppProbe
{
    internal static int Run()
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var settings = ProbeProgram.Settings;
        var matches = typeof(AltTabHook).GetMethod("MatchesSameAppKey", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate<Func<Keys, bool>>();
        Check(matches(Keys.Oemtilde), "Alt+backtick is enabled by default");
        settings["SameAppHotKey"] = (int)Keys.F6;
        Check(matches(Keys.F6) && !matches(Keys.Oemtilde), "changing the shortcut replaces the default");
        settings["EnableHotKey"] = settings["Alt"] = settings["Shift"] = true;
        settings["Ctrl"] = settings["WindowsKey"] = false;
        settings["HotKey"] = (int)Keys.F6;
        Check(!matches(Keys.F6), "existing activation shortcut wins the reverse collision");
        settings["EnableHotKey"] = settings["EnableSameAppHotKey"] = false;
        Check(!matches(Keys.F6), "opt-out disables cycling");
        settings["GroupAppWindows"] = true;
        settings["AutoSwitch"] = false;

        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Theme.Apply();
            var panel = new MainWindow();
            app.MainWindow = panel;
            void Drain() => panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            void ExpectForeground(AppWindow target)
            {
                var deadline = Environment.TickCount64 + 2000;
                do
                {
                    Drain();
                    if (SystemWindow.ForegroundWindow?.HWnd == target.HWnd) return;
                } while (Environment.TickCount64 < deadline);
                throw new InvalidOperationException($"Foreground transition to {target.Title} did not complete.");
            }
            Drain();
            var type = typeof(MainWindow);
            var begin = type.GetMethod("BeginSameAppCycle", hidden)
                .CreateDelegate<Func<SystemWindow, List<AppWindow>, bool, bool>>(panel);
            var cycle = type.GetMethod("SameAppPressed", hidden).CreateDelegate<Func<bool, bool>>(panel);
            var selected = type.GetMethod("GetSelectedWindowHandle", hidden).CreateDelegate<Func<IntPtr>>(panel);
            var remember = type.GetMethod("RememberForeground", hidden).CreateDelegate<Action<IntPtr>>(panel);
            var first = Fixture("A");
            var second = Fixture("B");
            var third = Fixture("C");
            var other = Fixture("Other");
            // Simulate a different process name without launching or targeting any outside app.
            typeof(AppWindow).GetField("_processTitle", hidden).SetValue(other, "OtherFixture");
            Check(!begin(first, [first, other], false) && !panel.IsVisible, "one eligible window passes through");
            AppShortcutProbe.ActivateFixture((Window)HwndSource.FromHwnd(first.HWnd).RootVisual, first.HWnd);
            ExpectForeground(first);
            Check(begin(first, [first, second, other], false), "two eligible windows accept the gesture");
            ExpectForeground(second);
            Check(!panel.IsVisible && SystemWindow.ForegroundWindow.HWnd == second.HWnd,
                "two windows switch immediately without a panel");

            remember(second.HWnd);
            remember(third.HWnd);
            Check(begin(first, [second, first, other, third], false), "three windows open a cycle");
            var rows = (List<AppWindowViewModel>)type.GetField("_unfilteredWindowList", hidden).GetValue(panel);
            Check(panel.IsVisible && rows.Select(row => row.HWnd).SequenceEqual(new[] { first.HWnd, third.HWnd, second.HWnd })
                && selected() == third.HWnd, "only same-app fixtures appear in global MRU order, even with grouping");
            Check(cycle(false) && selected() == second.HWnd && cycle(false) && selected() == first.HWnd,
                "forward navigation wraps");
            Check(cycle(true) && selected() == second.HWnd, "Shift reverses and wraps");
            var closing = rows.Single(row => row.HWnd == third.HWnd);
            ((Window)HwndSource.FromHwnd(third.HWnd).RootVisual).Close();
            type.GetMethod("RemoveWindowFromAllLists", hidden).Invoke(panel, new object[] { closing });
            Check(cycle(false) && selected() == first.HWnd && cycle(false) && selected() == second.HWnd,
                "closing a same-app member keeps both survivors reachable with grouping enabled");
            ProbeProgram.LoadPanel(panel);
            Check(((List<AppWindowViewModel>)type.GetField("_unfilteredWindowList", hidden).GetValue(panel))
                .Select(row => row.HWnd).SequenceEqual(new[] { first.HWnd, second.HWnd }),
                "reloading the cycle cannot resurrect a closed window");
            var hook = type.GetField("_altTabHook", hidden).GetValue(panel);
            object[] release = { new LowLevelKeyboardMessage(0x0105, (int)Keys.LMenu, 0, 0, 0, IntPtr.Zero), false };
            typeof(AltTabHook).GetMethod("OnMessageIntercepted", hidden).Invoke(hook, release);
            ExpectForeground(second);
            Check(!panel.IsVisible && type.GetField("_sameAppWindows", hidden).GetValue(panel) == null &&
                SystemWindow.ForegroundWindow.HWnd == second.HWnd, "Alt release commits and clears the session");
            return 0;
        }
        finally
        {
            app.Shutdown();
        }
    }

    private static AppWindow Fixture(string title)
    {
        var window = new Window { Title = "Same-app fixture " + title, Width = 280, Height = 120, ShowActivated = false };
        window.Show();
        return new AppWindow(new WindowInteropHelper(window).Handle);
    }

    private static void Check(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException(description);
        Console.WriteLine("PASS: " + description);
    }
}
