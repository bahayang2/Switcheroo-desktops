using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Switcheroo;

internal static class CloseConfirmationProbe
{
    internal static int Run(string directory = null)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Theme.Apply();
            var fixtures = Enumerable.Range(1, 6).Select(i =>
            {
                var w = new Window { Title = $"Close confirmation fixture {i}", Width = 240, Height = 120, ShowActivated = false };
                w.Show();
                return w;
            }).ToDictionary(w => new WindowInteropHelper(w).Handle);
            var panel = new MainWindow();
            app.MainWindow = panel;
            ProbeProgram.ShowPanel(panel);
            var type = typeof(MainWindow);
            var lists = (IList)type.GetField("_listBoxes", hidden).GetValue(panel);
            AppWindowViewModel[] Fixtures(ListBox box) => box.Items.Cast<AppWindowViewModel>()
                .Where(row => fixtures.ContainsKey(row.HWnd)).ToArray();
            var list = lists.Cast<ListBox>().Single(box => Fixtures(box).Length == fixtures.Count);
            type.GetMethod("SetActiveColumn", hidden).Invoke(panel, new object[] { lists.IndexOf(list), Type.Missing, false });
            var rows = Fixtures(list);
            var pinned = rows[0];
            typeof(AppWindowViewModel).GetProperty("IsPinned").SetValue(pinned, true);
            Require((int)ProbeProgram.Settings["CloseConfirmationThreshold"] == 2, "default threshold is two");

            Request(new[] { rows[1] }, true, dialog =>
            {
                Require(((Button)dialog.FindName("CancelButton")).IsCancel, "Escape cancels the column prompt");
                ((ComboBox)dialog.FindName("ThresholdPicker")).SelectedItem = 5;
                dialog.DialogResult = false;
            });
            Require(fixtures.Values.All(w => w.IsVisible) && (int)ProbeProgram.Settings["CloseConfirmationThreshold"] == 2,
                "cancel preserves windows and threshold");
            Request(new[] { pinned }, false, dialog =>
            {
                var confirm = (Button)dialog.FindName("ConfirmButton");
                Require(!confirm.IsEnabled && confirm.IsDefault, "Enter cannot close an excluded pin");
                ((CheckBox)dialog.FindName("IncludePinned")).IsChecked = true;
                Require(confirm.IsEnabled, "explicit pin opt-in enables close");
                dialog.DialogResult = false;
            });
            TitleFormatter.Anonymize = true;
            try
            {
                Request(rows, false, dialog =>
                {
                    var checks = Children<CheckBox>(dialog).Where(box => box.Name == "WindowCheck").ToArray();
                    Require(checks.Length == rows.Length && checks.Select((box, index) =>
                        ((TextBlock)box.Content).Text == TitleFormatter.GetFakeTitle(rows[index].HWnd.ToInt32()) &&
                        Equals(box.ToolTip, ((TextBlock)box.Content).Text)).All(ok => ok),
                        "anonymous captions and tooltips use only masked titles");
                    dialog.DialogResult = false;
                });
            }
            finally { TitleFormatter.Anonymize = false; }
            Request(new[] { rows[5] }, true, dialog =>
            {
                fixtures[rows[5].HWnd].Hide();
                Click((Button)dialog.FindName("ConfirmButton"));
            });
            Require(((TextBlock)panel.FindName("BatchStatus")).Visibility != Visibility.Visible &&
                list.Items.Contains(rows[5]), "window lost while editing is not counted or sent for closing");
            fixtures[rows[5].HWnd].Show();
            var batch = rows.Take(5).ToArray();
            list.SelectedItems.Clear();
            foreach (var row in batch) list.SelectedItems.Add(row);
            bool refuse = true;
            fixtures[rows[1].HWnd].Closing += (_, e) => e.Cancel = refuse;
            Request(batch, false, dialog =>
            {
                var confirm = (Button)dialog.FindName("ConfirmButton");
                var pins = (CheckBox)dialog.FindName("IncludePinned");
                var apps = (ItemsControl)dialog.FindName("Applications");
                var checks = Children<CheckBox>(apps).Where(box => box.Name == "WindowCheck").ToArray();
                var group = Children<CheckBox>(apps).Single(box => box.Name == "AppCheck");
                var expand = Children<ToggleButton>(apps).Single(button => button.Name == "ExpandGroup");
                var all = (Button)dialog.FindName("SelectAll");
                var none = (Button)dialog.FindName("SelectNone");
                Require(checks.Length == batch.Length && !checks[0].IsEnabled && checks[0].IsChecked == false &&
                    checks.Skip(1).All(box => box.IsChecked == true) && group.IsChecked == true,
                    "the pin is visible but only eligible children are selected");
                Click(none);
                Require(group.IsChecked == false && !confirm.IsEnabled && Equals(confirm.Content, "Close (0)"),
                    "select none disables confirmation");
                Click(all);
                Require(group.IsChecked == true && checks[0].IsChecked == false && Equals(confirm.Content, "Close (4)"),
                    "select all respects pin exclusion");
                group.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                Require(checks.All(box => box.IsChecked == false), "group deselection clears its windows");
                group.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                Require(checks[0].IsChecked == false && checks.Skip(1).All(box => box.IsChecked == true),
                    "app selection cannot bypass pin exclusion");
                checks[3].SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                checks[4].SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                Require(group.IsChecked == null && ((TextBlock)dialog.FindName("Totals")).Text ==
                    "Total: 5   ·   Pinned: 1   ·   To close: 2", "individual changes set mixed state and exact totals");
                expand.IsChecked = false;
                dialog.UpdateLayout();
                Require(!checks[1].IsVisible && group.IsChecked == null, "collapsing preserves partial selection");
                expand.IsChecked = true;
                dialog.UpdateLayout();
                Require(checks[1].IsVisible && checks[3].IsChecked == false, "expanding restores the edited list");
                Require(pins.IsChecked == false && Equals(confirm.Content, "Close (2)") && apps.Items.Count == 1,
                    "mixed selection excludes pins and groups targets by application");
                if (directory != null)
                {
                    ProcessHighlightsProbe.SaveImage(dialog, Path.Combine(directory, "close-confirmation.png"));
                    ProcessHighlightsProbe.SaveImage((FrameworkElement)dialog.Content, Path.Combine(directory, "close-confirmation-editable.png"));
                }
                pins.IsChecked = true;
                Require(Equals(confirm.Content, "Close (3)"), "including pins updates count");
                checks[0].SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                Require(Equals(confirm.Content, "Close (2)") && !checks[3].IsChecked.Value,
                    "opted-in pins are individually editable without resetting exclusions");
                pins.IsChecked = false;
                ((ComboBox)dialog.FindName("ThresholdPicker")).SelectedItem = 3;
                confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            refuse = false;
            Require(fixtures[pinned.HWnd].IsVisible && !fixtures[rows[2].HWnd].IsVisible &&
                list.SelectedItems.Count == 1 && list.SelectedItem == rows[1], "failed target stays selected; pin survives");
            Require(fixtures[rows[3].HWnd].IsVisible && fixtures[rows[4].HWnd].IsVisible &&
                ((TextBlock)panel.FindName("BatchStatus")).Text == "Closed: 1 · Failed: 1",
                "unchecked originals stay open and out of the native close result");
            Require((int)ProbeProgram.Settings["CloseConfirmationThreshold"] == 3, "confirmed threshold applies");
            Request(new[] { rows[1] }, false);
            Require(!fixtures[rows[1].HWnd].IsVisible, "ordinary single retry skips prompt");
            Request(new[] { rows[2], rows[3], rows[4] }, false);
            Require(!fixtures[rows[3].HWnd].IsVisible && !fixtures[rows[4].HWnd].IsVisible,
                "stale row does not count towards the threshold");
            ProbeProgram.Settings["MaximumResultCountEnabled"] = false;
            ((TextBox)panel.FindName("tb")).Text = "app:Switcheroo \"Close confirmation fixture\"";
            list.SelectedItem = pinned;
            Request(new[] { pinned }, false, dialog =>
            {
                ((CheckBox)dialog.FindName("IncludePinned")).IsChecked = true;
                ((Button)dialog.FindName("ConfirmButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            Require(!fixtures[pinned.HWnd].IsVisible && fixtures[rows[5].HWnd].IsVisible, "explicit opt-in closes only the pin");
            type.GetMethod("ShowJumpHints", hidden).Invoke(panel, new object[] { true });
            Require(((TextBlock)panel.FindName("SearchRank")).Text == "1 / 1" &&
                list.SelectedItem == rows[5] && rows[5].ShortcutLabel == "Ctrl+1",
                "closing a search result without a cap reranks the remaining shortcut and counter");
            return 0;

            void Request(AppWindowViewModel[] targets, bool column, Action<CloseConfirmationWindow> respond = null)
            {
                Require(targets.All(row => fixtures.ContainsKey(row.HWnd)), "only fixture handles are requested");
                Exception error = null;
                bool shown = false;
                var callback = panel.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    var dialog = panel.OwnedWindows.OfType<CloseConfirmationWindow>().SingleOrDefault();
                    if (dialog == null) return;
                    shown = true;
                    try { respond?.Invoke(dialog); }
                    catch (Exception ex) { error = ex; }
                    finally { if (dialog.IsVisible) dialog.DialogResult = false; }
                }));
                var operation = (Task)type.GetMethod("RequestCloseAsync", hidden).Invoke(panel, new object[] { targets, column });
                callback.Abort();
                if (error != null) throw error;
                Require(shown == (respond != null), "confirmation follows threshold and overrides");
                if (!operation.IsCompleted)
                {
                    var frame = new DispatcherFrame();
                    var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
                    timeout.Tick += (_, _) => frame.Continue = false;
                    operation.GetAwaiter().OnCompleted(() => frame.Continue = false);
                    timeout.Start();
                    try { Dispatcher.PushFrame(frame); }
                    finally { timeout.Stop(); }
                    if (!operation.IsCompleted) throw new TimeoutException("Fixture close timed out.");
                }
                operation.GetAwaiter().GetResult();
            }
        }
        finally { app.Shutdown(); }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));

    private static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var descendant in Children<T>(child)) yield return descendant;
        }
    }

    private static void Require(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        Console.WriteLine("PASS: " + description);
    }
}
