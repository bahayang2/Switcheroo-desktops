using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Switcheroo;
using Switcheroo.Core;

internal static class BringHereProbe
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static int Run()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Theme.Apply();
            var fixtures = Enumerable.Range(1, 3).Select(i =>
            {
                var window = new Window { Title = $"Bring here fixture {i}", Width = 280, Height = 120, ShowActivated = false };
                window.Show();
                return window;
            }).ToArray();
            var handles = fixtures.Select(w => new WindowInteropHelper(w).Handle).ToArray();
            var panel = new MainWindow { ShowActivated = false };
            app.MainWindow = panel;
            ProbeProgram.ShowPanel(panel, activate: false);
            var type = typeof(MainWindow);
            var lists = (IList)type.GetField("_listBoxes", Hidden).GetValue(panel);
            var list = lists.Cast<ListBox>().Single(l => l.Items.Cast<AppWindowViewModel>()
                .Count(row => handles.Contains(row.HWnd)) == handles.Length);
            var rows = list.Items.Cast<AppWindowViewModel>().Where(r => handles.Contains(r.HWnd)).ToArray();
            type.GetMethod("SetActiveColumn", Hidden).Invoke(panel, new object[] { lists.IndexOf(list), Type.Missing, false });
            list.SelectedItems.Clear();
            list.SelectedItems.Add(rows[0]);
            list.SelectedItems.Add(rows[1]);
            list.ScrollIntoView(rows[0]);
            panel.UpdateLayout();
            var menu = ((ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(rows[0])).ContextMenu;
            var item = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Tag, "BringHere"));
            void Populate(AppWindowViewModel row) =>
                type.GetMethod("PopulateWindowActions", Hidden).Invoke(panel, new object[] { menu, row });
            Populate(rows[0]);
            Require(Equals(item.Header, "Bring 2 windows here") &&
                ((AppWindowViewModel[])item.CommandParameter).SequenceEqual(rows.Take(2)), "selected menu batch");
            Populate(rows[2]);
            Require(Equals(item.Header, "Bring here") &&
                ((AppWindowViewModel[])item.CommandParameter).Single() == rows[2], "unselected menu row is isolated");

            var status = (TextBlock)panel.FindName("BatchStatus");
            var undo = (Button)panel.FindName("UndoMoveButton");
            var snapshot = (Dictionary<IntPtr, Guid?>)type.GetField("_searchDesktopIds", Hidden).GetValue(panel);
            var source = Guid.NewGuid();
            var target = Guid.NewGuid();
            var assignments = handles.ToDictionary(h => h, _ => source);
            var calls = new List<IntPtr>();
            var activated = new List<IntPtr>();
            Guid? current = target;
            bool confirm = true;
            Func<IntPtr, Guid, bool> move = (handle, id) =>
            {
                calls.Add(handle);
                if (handle == rows[1].HWnd)
                    return false;
                if (confirm)
                    assignments[handle] = id;
                return true;
            };
            void Bring(Guid origin, params AppWindowViewModel[] selection)
            {
                foreach (var row in selection)
                    snapshot[row.HWnd] = origin;
                type.GetMethod("BringRowsHere", Hidden).Invoke(panel, new object[]
                {
                    selection, (Func<Guid?>)(() => current), (Func<IntPtr, Guid?>)(h => assignments[h]),
                    move, (Action<AppWindowViewModel>)(r => activated.Add(r.HWnd))
                });
            }

            Bring(source, rows);
            Require(panel.IsVisible && activated.Count == 0 && assignments[rows[0].HWnd] == target &&
                status.Text == "Moved: 2 · Failed: 1" && undo.Visibility == Visibility.Visible &&
                list.SelectedItems.Count == 1 && ((AppWindowViewModel)list.SelectedItem).HWnd == rows[1].HWnd,
                "partial bring keeps panel open and selects failure");
            assignments[rows[2].HWnd] = Guid.NewGuid();
            calls.Clear();
            undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(calls.SequenceEqual(new[] { rows[0].HWnd }) && assignments[rows[0].HWnd] == source &&
                status.Text == "Restored: 1 · Failed: 1", "undo skips externally moved fixture");
            assignments[rows[2].HWnd] = target;
            undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(calls.Last() == rows[2].HWnd && status.Text == "Restored: 1 · Failed: 0", "retry failed undo");
            calls.Clear();
            current = null;
            Bring(source, rows[0]);
            current = target;
            Bring(target, rows[0]);
            fixtures[Array.IndexOf(handles, rows[2].HWnd)].Close();
            Bring(source, rows[2]);
            Require(calls.Count == 0 && activated.Count == 0, "unknown desktop, stale source and closed window are rejected");
            confirm = false;
            Bring(source, rows[0]);
            Bring(source, rows[1]);
            Require(activated.Count == 0 && panel.IsVisible, "unconfirmed and denied moves never activate");
            confirm = true;
            calls.Clear();
            Bring(source, rows[0]);
            Bring(target, rows[0]);
            Require(activated.SequenceEqual(new[] { rows[0].HWnd, rows[0].HWnd }) && calls.Count == 1 &&
                undo.Visibility == Visibility.Collapsed, "confirmed move and already-here both activate the original row");

            if (Environment.GetEnvironmentVariable("SWITCHEROO_BRING_HERE_REAL") == "1")
            {
                var manager = new VirtualDesktopManager();
                var panelHandle = new WindowInteropHelper(panel).Handle;
                var here = manager.GetCurrentDesktopId(panelHandle);
                var other = manager.GetDesktops().FirstOrDefault(d => d.Id != Guid.Empty && d.Id != here);
                if (here == null || other == null)
                    Console.WriteLine($"SKIP: real bring requires two desktops; current panel confirmed={here.HasValue}, " +
                        $"available desktops={manager.GetDesktops().Count}.");
                else
                {
                    var fixture = rows[0];
                    Require(manager.TryMoveWindowToDesktop(fixture.HWnd, other.Id, out var reason), reason ?? "fixture moved away");
                    snapshot[fixture.HWnd] = other.Id;
                    Populate(fixture);
                    Require(((AppWindowViewModel[])item.CommandParameter).Single() == fixture, "only the owned fixture is targeted");
                    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    Require(panel.IsVisible && manager.GetCurrentDesktopId(panelHandle) == here &&
                        manager.GetWindowDesktopId(fixture.HWnd) == here, "menu brings fixture without changing desktops");
                }
            }
            return 0;
        }
        finally
        {
            app.Shutdown();
        }
    }

    private static void Require(bool result, string message)
    {
        if (!result)
            throw new InvalidOperationException(message);
        Console.WriteLine("PASS: " + message);
    }
}
