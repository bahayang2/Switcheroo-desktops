using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ManagedWinapi.Hooks;
using Switcheroo;
using Keys = System.Windows.Forms.Keys;

internal static class AltTabCallbackProbe
{
    internal static int Run()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Theme.Apply();
            var panel = new MainWindow { ShowActivated = false };
            app.MainWindow = panel;
            var first = ShowFixture("Alt+Tab callback fixture A");
            var second = ShowFixture("Alt+Tab callback fixture B");
            ProbeProgram.ShowPanel(panel, activate: false);
            var type = typeof(MainWindow);
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var columns = (IList)type.GetField("_visibleListBoxes", hidden).GetValue(panel);
            var index = (int)type.GetField("_activeColumnIndex", hidden).GetValue(panel);
            var list = (ListBox)columns[index];
            var handles = list.Items.OfType<AppWindowViewModel>().Select(row => row.HWnd).ToHashSet();
            if (!panel.IsVisible || !handles.Contains(first) || !handles.Contains(second))
                throw new InvalidOperationException("The probe panel must be visible with both fixture windows in the active column.");

            var callback = type.GetMethod("AltTabPressed", hidden)
                .CreateDelegate<Action<object, AltTabHookEventArgs>>(panel);
            var settings = ProbeProgram.Settings;
            int last = list.Items.Count - 1;
            Check("disabled shortcut is forwarded and preserves selection", false, false, (last, last));
            Check("forward Alt+Tab wraps to the first row", true, false, (last, 0));
            Check("reverse Alt+Tab wraps to the last row", true, true, (0, last));

            // Replay the native hook message without posting any WPF keyboard event or injecting desktop input.
            var opened = type.GetField("_openedByAltTab", hidden);
            var auto = type.GetField("_altTabAutoSwitch", hidden);
            var hook = type.GetField("_altTabHook", hidden).GetValue(panel);
            var native = hook.GetType().GetMethod("OnMessageIntercepted", hidden);
            var press = hook.GetType().GetMethod("OnPressed", hidden)
                .CreateDelegate<Func<bool, bool, bool, AltTabHookEventArgs>>(hook);
            list.SelectedIndex = last;
            if (press(false, false, true).Handled)
                throw new InvalidOperationException("Disabled replacement must pass Tab through to Windows.");
            settings["AltTabHook"] = true;
            try
            {
                if (!press(false, false, false).Handled || list.SelectedIndex != last)
                    throw new InvalidOperationException("Windows must receive the handled decision before UI navigation runs.");
                Release(Keys.LMenu);
                if (!panel.IsVisible || list.SelectedIndex != 0)
                    throw new InvalidOperationException("Queued Tab did not advance before fast Alt release.");
                Console.WriteLine("PASS: synchronous suppression and queued Tab with fast Alt release");
                foreach (var (shift, ctrl, caps, expected) in new[]
                {
                    (false, false, true, last), (false, false, false, 0),
                    (true, false, true, last), (false, true, true, 0)
                })
                {
                    var args = press(shift, ctrl, caps);
                    Drain();
                    if (!args.Handled || args.ShiftDown != shift || !panel.IsVisible || list.SelectedIndex != expected)
                        throw new InvalidOperationException($"CapsLock={caps}, Shift={shift}, Ctrl={ctrl}: expected {expected}, got {list.SelectedIndex}");
                    Console.WriteLine($"PASS: CapsLock={caps}, Shift={shift}, Ctrl={ctrl}: row {expected}");
                }
            }
            finally { settings["AltTabHook"] = false; }
            list.SelectedItems.Clear();
            list.SelectedItem = list.Items.OfType<AppWindowViewModel>().Single(row => row.HWnd == second);
            auto.SetValue(panel, true);
            Release(Keys.LMenu);
            RequireVisible("Alt release outside an Alt+Tab session leaves the panel unchanged");
            opened.SetValue(panel, true);
            Release(Keys.Tab);
            RequireVisible("releasing Tab preserves the active selection and panel");
            var search = (TextBox)panel.FindName("tb");
            search.IsEnabled = false;
            AppShortcutProbe.ActivateFixture(panel, new WindowInteropHelper(panel).Handle);
            type.GetMethod("AltTabReleased", hidden).Invoke(panel, new object[] { true });
            Drain();
            RequireVisible("holding Ctrl at Alt release keeps the panel open");
            if (!search.IsKeyboardFocused || (bool)auto.GetValue(panel))
                throw new InvalidOperationException("Ctrl release mode did not focus search and disable auto switching.");
            Console.WriteLine("PASS: Ctrl at Alt release enters search without changing the selected window");
            auto.SetValue(panel, false);
            Release(Keys.LMenu);
            RequireVisible("Alt release respects disabled automatic switching");
            auto.SetValue(panel, true);
            type.GetMethod("SelectAppShortcut", hidden).Invoke(panel, new object[] { 9 });
            Release(Keys.LMenu);
            RequireVisible("unassigned digits suppress automatic switching even without WPF KeyUp");
            Release(Keys.LMenu);
            if (panel.IsVisible || (bool)opened.GetValue(panel))
                throw new InvalidOperationException("Native left Alt release did not finish the selection without WPF KeyUp.");
            Console.WriteLine("PASS: native left Alt release finishes the selection and dismisses the panel without WPF KeyUp");
            return 0;

            void Drain() => panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

            void Release(Keys key)
            {
                object[] args = { new LowLevelKeyboardMessage(0x0105, (int)key, 0, 0, 0, IntPtr.Zero), false };
                native.Invoke(hook, args);
                if ((bool)args[1])
                    throw new InvalidOperationException("Native release must still be forwarded to Windows.");
                Drain();
            }

            void RequireVisible(string label)
            {
                if (!panel.IsVisible || list.SelectedItem is not AppWindowViewModel row || row.HWnd != second)
                    throw new InvalidOperationException(label);
                Console.WriteLine("PASS: " + label);
            }

            void Check(string label, bool enabled, bool shift, (int Start, int Expected) selection)
            {
                list.SelectedIndex = selection.Start;
                // The already-visible branch does not call ActivateAndFocusMainWindow or send input.
                if (!panel.IsVisible)
                    throw new InvalidOperationException("The panel must stay visible before each callback.");
                var args = new AltTabHookEventArgs { ShiftDown = shift };
                settings["AltTabHook"] = enabled;
                try { callback(null, args); }
                finally { settings["AltTabHook"] = false; }
                if (!panel.IsVisible || args.Handled != enabled || list.SelectedIndex != selection.Expected)
                    throw new InvalidOperationException(
                        $"Alt+Tab callback: {label}; visible={panel.IsVisible}, handled={args.Handled}, row={list.SelectedIndex}.");
                Console.WriteLine("PASS: " + label);
            }
        }
        finally
        {
            app.Shutdown();
        }
    }

    private static IntPtr ShowFixture(string title)
    {
        var window = new Window { Title = title, Width = 300, Height = 120, ShowActivated = false };
        window.Show();
        return new WindowInteropHelper(window).Handle;
    }
}
