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

internal static class BatchActionsProbe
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
                var window = new Window { Title = $"Switcheroo batch fixture {i}", Width = 280, Height = 120, ShowActivated = false };
                window.Show();
                return window;
            }).ToArray();
            var handles = fixtures.Select(w => new WindowInteropHelper(w).Handle).ToArray();
            var panel = new MainWindow { ShowActivated = false };
            app.MainWindow = panel;
            ProbeProgram.ShowPanel(panel, activate: false);
            var type = typeof(MainWindow);
            var lists = (IList)type.GetField("_listBoxes", Hidden).GetValue(panel);
            var list = lists.Cast<ListBox>().Single(l => Rows(l).Length == handles.Length);
            var rows = Rows(list);
            type.GetMethod("SetActiveColumn", Hidden).Invoke(panel, new object[] { lists.IndexOf(list), Type.Missing, false });
            Require(list.SelectionMode == SelectionMode.Extended, "the panel supports Ctrl/Shift selection");
            list.SelectedItems.Clear();
            list.SelectedItems.Add(rows[0]);
            list.SelectedItems.Add(rows[1]);
            list.ScrollIntoView(rows[0]);
            panel.UpdateLayout();
            var menu = ((ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(rows[0])).ContextMenu;
            MenuItem Item(string tag) => menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, tag));
            void Populate(AppWindowViewModel row) =>
                type.GetMethod("PopulateWindowActions", Hidden).Invoke(panel, new object[] { menu, row });
            Populate(rows[0]);
            Require(Equals(Item("MoveDesktop").Header, "Move 2 windows") &&
                Equals(Item("BatchClose").Header, "Close 2 windows"), "the menu counts selected windows");
            Populate(rows[2]);
            Require(Item("BatchClose").Visibility == Visibility.Collapsed &&
                Item("ClearSelection").Visibility == Visibility.Collapsed, "an unrelated row has single-window actions");
            Populate(rows[1]);
            Item("ClearSelection").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Require(list.SelectedItems.Count == 0, "clear selection removes the whole batch");

            var source = Guid.NewGuid();
            var target = Guid.NewGuid();
            var desktops = new[] { new VirtualDesktop(source, "A"), new VirtualDesktop(target, "B") };
            VirtualDesktop Adjacent(Guid id, int direction) => (VirtualDesktop)type.GetMethod("AdjacentDesktop", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { desktops, id, direction });
            Require(Adjacent(source, 1) == desktops[1] && Adjacent(target, -1) == desktops[0] &&
                Adjacent(target, 1) == null && Adjacent(source, -1) == null, "adjacent desktop moves do not wrap");

            // The only mover writes to the fixture dictionary, never to Windows.
            var assignments = handles.ToDictionary(handle => handle, _ => source);
            var calls = new List<IntPtr>();
            Func<IntPtr, Guid?> desktopOf = handle => assignments[handle];
            Func<IntPtr, Guid, bool> move = (handle, id) =>
            {
                calls.Add(handle);
                if (handle == rows[1].HWnd)
                    return false;
                assignments[handle] = id;
                return true;
            };
            foreach (var row in rows)
                list.SelectedItems.Add(row);
            type.GetMethod("MoveBatch", Hidden).Invoke(panel, new object[] { rows, source, target, desktopOf, move, false });
            var status = (TextBlock)panel.FindName("BatchStatus");
            var undo = (Button)panel.FindName("UndoMoveButton");
            Require(status.Text == "Moved: 2 · Failed: 1" && undo.Visibility == Visibility.Visible &&
                list.SelectedItems.Count == 1 && ((AppWindowViewModel)list.SelectedItem).HWnd == rows[1].HWnd,
                "a refresh restores only the failed selection and offers undo");
            var deadline = type.GetField("_undoDeadline", Hidden);
            var expires = (long)deadline.GetValue(panel);
            type.GetMethod("ShowBatchStatus", Hidden).Invoke(panel,
                new object[] { "No adjacent desktop. Moved: {0} · Failed: {1}", 0, 1 });
            Require(undo.Visibility == Visibility.Visible && (long)deadline.GetValue(panel) == expires,
                "an unsuccessful command preserves undo without extending its deadline");
            fixtures[Array.IndexOf(handles, rows[2].HWnd)].Close();
            calls.Clear();
            undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(calls.SequenceEqual(new[] { rows[0].HWnd }) && assignments[rows[0].HWnd] == source &&
                status.Text == "Restored: 1 · Failed: 1", "undo skips both a failed move and a now-closed window");
            deadline.SetValue(panel, 0L);
            undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(undo.Visibility == Visibility.Collapsed && calls.Count == 1, "expired undo is unavailable");
            return 0;

            AppWindowViewModel[] Rows(ListBox column) => column.Items.Cast<AppWindowViewModel>()
                .Where(row => handles.Contains(row.HWnd)).ToArray();
        }
        finally
        {
            app.Shutdown();
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
        Console.WriteLine("PASS: " + message);
    }
}
