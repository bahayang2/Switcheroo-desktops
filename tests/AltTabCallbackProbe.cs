using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Switcheroo;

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
            return 0;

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
