using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Switcheroo;

// Open the probe directly; the desktop keystroke is Alt, not global Alt+Tab.
internal static class AltHeldPinProbe
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static Window panel;
    private static StreamWriter trace;
    private static DispatcherTimer settle;
    private static bool clickWasAltHeld;
    private static int initialVisibleRows;
    private static int initialItems;
    private static object[] expectedOrder;
    private static object[] selectedBefore;
    private static ListBox targetList;
    private static ScrollViewer viewport;
    private static IList desktopColumns;
    private static string action;
    private static readonly HashSet<string> passed = new HashSet<string>();

    internal static int Run(string folder)
    {
        try
        {
            using (trace = new StreamWriter(Path.Combine(folder, "alt-held-pin.log")) { AutoFlush = true })
            {
                var assembly = ProbeProgram.AppAssembly;
                var appType = assembly.GetType("Switcheroo.App", true);
                var app = (Application)Activator.CreateInstance(appType);
                assembly.GetType("Switcheroo.Theme", true).GetMethod("Apply").Invoke(null, null);
                var panelType = assembly.GetType("Switcheroo.MainWindow", true);
                panel = (Window)Activator.CreateInstance(panelType);
                panel.Title = "Switcheroo Alt-held Pin probe";
                panel.PreviewKeyUp += (sender, e) =>
                {
                    var key = e.Key == Key.System ? e.SystemKey : e.Key;
                    if (key is Key.LeftAlt or Key.RightAlt)
                        e.Handled = true; // Releasing Alt must not switch to an unrelated desktop window.
                };
                desktopColumns = (IList)panelType.GetField("_desktopColumns", Hidden).GetValue(panel);
                var grid = (Grid)panel.FindName("ColumnsGrid");
                var menu = (ContextMenu)grid.Resources["ListBoxItemContextMenu"];
                menu.Opened += MenuOpened;
                var pin = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "PinUnpin"));
                pin.Click += (sender, e) =>
                {
                    clickWasAltHeld = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
                    var process = ProcessName(pin.DataContext);
                    action = (string)pin.Header;
                    bool pinning = action == "Pin";
                    var column = desktopColumns.Cast<object>().Single(item =>
                        ReferenceEquals(item.GetType().GetProperty("ListBox").GetValue(item), targetList));
                    var baseOrder = (IEnumerable)column.GetType().GetProperty("DisplayOrder").GetValue(column);
                    expectedOrder = baseOrder.Cast<object>().OrderByDescending(item =>
                        StringComparer.OrdinalIgnoreCase.Equals(ProcessName(item), process)
                            ? pinning : (bool)item.GetType().GetProperty("IsPinned").GetValue(item)).ToArray();
                    selectedBefore = targetList.SelectedItems.Cast<object>().ToArray();
                    Log(action + "Click");
                    settle.Stop();
                    settle.Start();
                };

                settle = new DispatcherTimer(DispatcherPriority.ContextIdle, panel.Dispatcher)
                {
                    Interval = TimeSpan.FromMilliseconds(350)
                };
                settle.Tick += CheckSettled;

                var timeout = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
                timeout.Tick += (sender, e) =>
                {
                    timeout.Stop();
                    Log("END: diagnostic probe timed out.");
                    app.Shutdown(2);
                };
                timeout.Start();
                app.MainWindow = panel;
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    ProbeProgram.ShowPanel((MainWindow)panel);
                    // Set the panel's Alt-Tab mode without sending any global key events.
                    panelType.GetField("_altTabAutoSwitch", Hidden).SetValue(panel, true);
                    ((TextBox)panel.FindName("tb")).IsEnabled = false;
                    Log("READY; hold Alt, right-click a row and click Pin/Unpin; keep Alt held until PASS.");
                }));
                return app.Run();
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 2;
        }
    }

    private static void MenuOpened(object sender, RoutedEventArgs args)
    {
        var row = ((ContextMenu)sender).PlacementTarget as ListBoxItem;
        targetList = row == null ? null : ItemsControl.ItemsControlFromItemContainer(row) as ListBox;
        viewport = targetList == null ? null : (ScrollViewer)panel.GetType()
            .GetMethod("GetScrollViewer", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { targetList });
        initialVisibleRows = CountViewportRows();
        initialItems = targetList == null ? 0 : targetList.Items.Count;
    }

    private static void CheckSettled(object sender, EventArgs args)
    {
        settle.Stop();
        if (!clickWasAltHeld || (Keyboard.Modifiers & ModifierKeys.Alt) == 0 || initialVisibleRows < 2)
        {
            Log("INCONCLUSIVE: keep Alt held until at least half a second after the menu closes.");
            return;
        }
        int visibleRows = CountViewportRows();
        Log(string.Format("Visible rows: {0} -> {1}", initialVisibleRows, visibleRows));
        string failure = null;
        if (!panel.IsVisible || panel.Opacity == 0)
            failure = "dismissed the panel";
        else if (targetList.Items.Count != initialItems)
            failure = "changed the number of list items";
        else if (visibleRows < initialVisibleRows)
            failure = "lost rows from the viewport";
        else if (!targetList.Items.Cast<object>().SequenceEqual(expectedOrder))
            failure = "did not reorder the open panel";
        else if (!new HashSet<object>(targetList.SelectedItems.Cast<object>()).SetEquals(selectedBefore))
            failure = "changed the selected windows";
        if (failure != null)
        {
            Log("FAIL: Alt-held " + action + " " + failure + ".");
            Application.Current.Shutdown(2);
            return;
        }

        Log("PASS: Alt-held " + action + " sorted the open panel and retained its visible rows and selection.");
        passed.Add(action);
        if (passed.SetEquals(new[] { "Pin", "Unpin" }))
            Application.Current.Shutdown();
    }

    private static string ProcessName(object item)
    {
        var title = (string)item.GetType().GetProperty("ProcessTitle").GetValue(item);
        return title == null ? null : title.Trim();
    }

    private static int CountViewportRows()
    {
        if (targetList == null || viewport == null || !viewport.IsVisible) return 0;
        int count = 0;
        for (int i = 0; i < targetList.Items.Count; i++)
        {
            var row = targetList.ItemContainerGenerator.ContainerFromIndex(i) as ListBoxItem;
            if (row == null || !row.IsVisible || row.ActualHeight <= 0) continue;
            var y = row.TranslatePoint(new Point(), viewport).Y;
            if (y < viewport.ActualHeight && y + row.ActualHeight > 0) count++;
        }
        return count;
    }

    private static void Log(string message)
    {
        var line = DateTime.UtcNow.ToString("HH:mm:ss.fff") + " " + message;
        trace.WriteLine(line);
        Console.WriteLine(line);
    }
}
