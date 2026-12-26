using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Switcheroo;

internal static class FilterControlsProbe
{
    internal static string FirstChoiceName(ListBox choices)
    {
        choices.UpdateLayout();
        var peer = UIElementAutomationPeer.CreatePeerForElement(choices);
        return peer.GetChildren().First(child => child.GetAutomationControlType() == AutomationControlType.ListItem).GetName();
    }

    internal static int Run()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Theme.Apply();
            var panel = new MainWindow();
            app.MainWindow = panel;
            var fixtures = Enumerable.Range(0, 2).Select(i =>
                new Window { Title = "Filter fixture " + i, Width = 220, Height = 90, ShowActivated = false }).ToArray();
            foreach (var fixture in fixtures) fixture.Show();
            ProbeProgram.ShowPanel(panel);
            var search = (TextBox)panel.FindName("tb");
            var tags = (WrapPanel)panel.FindName("FilterTags");
            var popup = (Popup)panel.FindName("FilterPopup");
            var choices = (ListBox)panel.FindName("FilterChoices");
            var handler = typeof(MainWindow).GetMethod("HandleFilterKey", BindingFlags.NonPublic | BindingFlags.Instance);
            bool KeyHandled(Key key) => (bool)handler.Invoke(panel, new object[] { key, ModifierKeys.None });
            void Type(string text)
            {
                search.Text = text;
                search.CaretIndex = text.Length;
                panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            }
            static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            static void Check(bool ok, string message)
            {
                if (!ok) throw new InvalidOperationException(message);
            }

            Click((Button)panel.FindName("AddFilterButton"));
            Check(popup.IsOpen && choices.Items.Count >= 3, "Filter picker lacks choices");
            var pinned = FirstChoiceName(choices);
            Console.WriteLine($"Pinned choice name: {pinned}");
            Check(pinned == "is:pinned, results: 0", "Missing pinned label or zero count");
            Check(KeyHandled(Key.PageUp) && choices.SelectedIndex == 0, "Page Up must stop at the first choice");
            Check(KeyHandled(Key.Enter) && search.Text.Trim() == "is:pinned", "Pinned picker failed");
            Type("\"notes is:pinned desktop:1");
            Check(tags.Children.Count == 0 && !popup.IsOpen, "An unfinished phrase applied its contents as filters");
            Click((Button)panel.FindName("AddFilterButton"));
            Check(KeyHandled(Key.Enter) && tags.Children.Count == 1 &&
                search.Text == "is:pinned \"notes is:pinned desktop:1" && search.CaretIndex == search.Text.Length,
                "An explicit filter was swallowed by an unfinished phrase");
            search.Undo();
            Check(search.Text == "\"notes is:pinned desktop:1" && tags.Children.Count == 0,
                "Undo did not restore the original unfinished phrase");
            Type("app:Editor -\"notes is:minimized");
            Check(tags.Children.Count == 1, "An unfinished exclusion applied a state filter");
            Type("app:\"Two Words is:pinned");
            Check(tags.Children.Count == 0, "An unfinished app name created a nested filter");
            Type("\"notes is:pinned\" desktop:1");
            Check(tags.Children.Count == 1, "Closing a phrase did not resume filter parsing");
            Type("app:\"Two Words\" is:pinned ");
            var appTag = tags.Children[0];
            var clear = (Button)panel.FindName("ClearSearchButton");
            Check(clear.Visibility == Visibility.Collapsed, "A filter-only query showed the clear-keywords action");
            Type("app:\"Two Words\" is:pinned fixture");
            Check(clear.IsVisible, "Adding keywords did not show the clear action");
            Check(tags.Children[0] == appTag, "Editing keywords rebuilt unchanged filters");
            Type("prefix app:\"Two Words\" is:pinned fixture");
            Click((Button)tags.Children[0]);
            Check(search.Text == "prefix is:pinned fixture", "Removing a shifted filter used stale text offsets");
            Type("fixture app:");
            Check(popup.IsOpen && choices.Items.Cast<object>().Any(item =>
                (int)item.GetType().GetProperty("Count").GetValue(item) >= 2), "Missing grouped app counts");
            Check(KeyHandled(Key.Down) && KeyHandled(Key.Up) && KeyHandled(Key.Enter), "Completion navigation failed");
            Check(search.Text.StartsWith("fixture app:") && tags.Children.Count == 1 && !popup.IsOpen,
                "App completion lost query or tag");
            Check(!KeyHandled(Key.Up), "Closed completion stole navigation");
            Check(!KeyHandled(Key.PageDown), "Closed completion stole Page Down");
            Type("fixture desktop:");
            Check(popup.IsOpen, "Desktop completion missing at the end of the query");
            search.CaretIndex = "fixture".Length;
            Check(!popup.IsOpen, "A colon after the caret should not trigger completion");
            search.CaretIndex = search.Text.Length;
            Check(popup.IsOpen && KeyHandled(Key.Enter) && search.Text.Trim() == "fixture desktop:1",
                "Desktop completion failed");
            const string prefix = "fixture desktop:\"cur";
            Type(prefix);
            Check(popup.IsOpen, "Unfinished quoted desktop lost its suggestions");
            Type(prefix + " rent\" is:pinned");
            search.CaretIndex = prefix.Length;
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Check(!popup.IsOpen, "Completion can replace half of a quoted name at its inner space");
            Type("fixture desktop: is:pinned");
            search.CaretIndex = "fixture desktop:".Length;
            Check(popup.IsOpen && KeyHandled(Key.Enter) && search.Text == "fixture desktop:1 is:pinned",
                "Completing a token before another filter damaged its neighbor");
            Type("fixture app:\"Two Words\" is:pinned desktop:1");
            Check(tags.Children.Count == 3, "Quoted filter tags failed");
            Click((Button)tags.Children[0]);
            Check(search.Text == "fixture is:pinned desktop:1" && tags.Children.Count == 2,
                "Removal damaged adjacent terms");
            search.Undo();
            Check(search.Text == "fixture app:\"Two Words\" is:pinned desktop:1" && tags.Children.Count == 3,
                "Undo must restore the entire quoted filter without losing neighboring terms");
            search.Redo();
            Check(search.Text == "fixture is:pinned desktop:1" && tags.Children.Count == 2,
                "Redo must remove only the same filter");
            Type("app:");
            Check(popup.IsOpen && !KeyHandled(Key.Tab) && !popup.IsOpen, "Tab must pass to rank navigation");
            Type("desktop:");
            Check(KeyHandled(Key.Escape) && !popup.IsOpen && search.Text == "desktop:", "Escape damaged query");
            void ReleaseEscape()
            {
                var release = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(search), 0, Key.Escape)
                    { RoutedEvent = Keyboard.PreviewKeyUpEvent };
                search.RaiseEvent(release);
                Check(release.Handled && !popup.IsOpen && panel.IsVisible && search.Text == "desktop:",
                    "Escape release must not dismiss the panel or change the desktop query");
            }
            ReleaseEscape();
            Click((Button)panel.FindName("AddFilterButton"));
            Check(popup.IsOpen, "Desktop filter picker did not reopen");
            ReleaseEscape();
            const string partial = "\"Filter fixture\" is:";
            Type(partial);
            object Choice(string token) => choices.Items.Cast<object>().Single(item =>
                (string)item.GetType().GetProperty("Token").GetValue(item) == token);
            int Count(string token)
            {
                var choice = Choice(token);
                return (int)choice.GetType().GetProperty("Count").GetValue(choice);
            }
            void Refresh()
            {
                var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(search), 0, Key.F5)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                search.RaiseEvent(key);
                Check(key.Handled, "Open filter suggestions blocked the F5 refresh command");
                panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            }
            const string restored = "is:restored";
            Check(popup.IsOpen && Count(restored) == 2, "Expected two restored fixture windows");
            choices.SelectedItem = Choice(restored);
            fixtures[1].Title = "Renamed";
            Refresh();
            Check(popup.IsOpen && Count(restored) == 1 && choices.SelectedItem == Choice(restored) &&
                search.IsKeyboardFocused && search.Text == partial && search.CaretIndex == partial.Length,
                $"F5 must refresh suggestions without losing selection or input: open={popup.IsOpen}, count={Count(restored)}");
            fixtures[1].Title = "Filter fixture 1";
            Type(partial + "re");
            Refresh();
            Check(popup.IsOpen && Count(restored) == 2 && choices.SelectedIndex == -1,
                "F5 must not preselect an unselected partial completion");
            Type("app:Other app:pro");
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var snapshot = typeof(MainWindow).GetField("_unfilteredWindowList", hidden);
            var original = (System.Collections.Generic.List<AppWindowViewModel>)snapshot.GetValue(panel);
            var appKey = typeof(AppWindowViewModel).GetField("_appKey", hidden);
            var read = typeof(AppWindowViewModel).GetField("_appKeyRead", hidden);
            var open = typeof(MainWindow).GetMethod("ShowFilterChoices", hidden);
            AppWindowViewModel Fixture(string name)
            {
                var row = new AppWindowViewModel(original[0].AppWindow);
                appKey.SetValue(row, name);
                read.SetValue(row, true);
                return row;
            }
            var rows = new[] { "Editor", "Editor Pro", "editor Pro Plus", "Editor Pro", "App3" }.Select(Fixture).ToList();
            snapshot.SetValue(panel, rows);
            try
            {
                Type("app:Ed");
                Check(FirstChoiceName(choices) == "app:Editor, results: 4", "Missing app label or result count");
                var editorChoices = choices.ItemsSource;
                search.SelectedText = "i";
                Check(search.SelectedText == "i" && !popup.IsOpen, "Selecting text should close suggestions");
                search.CaretIndex = search.Text.Length;
                panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Check(search.Text == "app:Edi", "Collapsing the selection lost the longer prefix");
                Check(popup.IsOpen && choices.ItemsSource == editorChoices && choices.SelectedIndex == -1 &&
                    Count("app:Editor") == 4, "Equivalent suggestions should keep their list without preselection");
                Check(KeyHandled(Key.Down) && KeyHandled(Key.Enter) && search.Text.Trim() == "app:Editor",
                    "A retained suggestion must replace the latest prefix");
                var applyLanguage = ProbeProgram.AppAssembly.GetType("Switcheroo.UiStrings")
                    .GetMethod("Apply", BindingFlags.NonPublic | BindingFlags.Static);
                applyLanguage.Invoke(null, ["zh-TW"]);
                Type("app:Editor");
                Check(FirstChoiceName(choices) == "app:Editor，4 筆結果", "Missing translated result count");
                applyLanguage.Invoke(null, ["en"]);
                Type("app:Other app:pro");
                open.Invoke(panel, new object[] { null });
                Check(Count("app:Editor") == 3 && Count("app:\"Editor Pro\"") == 3 &&
                    Count("app:\"editor Pro Plus\"") == 1 && Count("app:App3") == 0,
                    "App counts must replace only the first app filter and include substring matches");
                var tokens = choices.Items.Cast<object>().Select(c => (string)c.GetType().GetProperty("Token").GetValue(c))
                    .Where(token => token?.StartsWith("app:") == true);
                Check(tokens.SequenceEqual(new[] { "app:Editor", "app:\"Editor Pro\"", "app:\"editor Pro Plus\"", "app:App3" }),
                    "App options must remain ordered with zero-result choices last");
                rows.AddRange(Enumerable.Range(0, 30).Select(i => Fixture($"Program{i:D2}")));
                search.Focus();
                open.Invoke(panel, new object[] { null });
                panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var scroll = (ScrollViewer)typeof(MainWindow).GetMethod("GetScrollViewer", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { choices });
                int page = (int)scroll.ViewportHeight;
                Check(scroll.CanContentScroll && page > 1 && page < choices.Items.Count, "Expected multiple logical pages");
                Check(KeyHandled(Key.PageDown) && choices.SelectedIndex == page && search.IsKeyboardFocused,
                    "Page Down should move one visible page without taking keyboard focus");
                Check(KeyHandled(Key.PageUp) && choices.SelectedIndex == 0, "Page Up should return to the first choice");
                choices.SelectedIndex = choices.Items.Count - 2;
                Check(KeyHandled(Key.PageDown) && choices.SelectedIndex == choices.Items.Count - 1 &&
                    search.Text == "app:Other app:pro" && popup.IsOpen, "Page Down must stop at the last choice without applying it");
                const string keys = "abcdefgh";
                rows.Clear();
                rows.AddRange(Enumerable.Range(0, keys.Length).Select(i => Fixture(keys.Remove(i, 1))));
                Type(string.Join(" ", keys.Select(key => $"app:{key}")) + " ");
                var repairs = (StackPanel)panel.FindName("FilterRepairs");
                var repairScroll = (ScrollViewer)panel.FindName("RepairScroll");
                Check(repairs.Children.Count == keys.Length && repairScroll.ScrollableHeight > 0,
                    "Expected one off-screen repair for each missing letter");
                ProbeProgram.WheelDown(repairs.Children[0]);
                panel.UpdateLayout();
                Check(repairScroll.VerticalOffset > 0, "Wheel over filter repairs did not scroll the suggestions");

                rows.Clear();
                rows.AddRange(new[] { "Beta Pro", "Alpha Pro", "Alpha Pro", "Alpha Beta", "Unrelated" }.Select(Fixture));
                Type("app:Pro app:Beta app:\"Pro\" app:Alpha ");
                var fixes = repairs.Children.Cast<Button>().ToArray();
                Check(fixes.Length == 2 && fixes[0].ToolTip.ToString().Contains("app:Beta · 2 ") &&
                    fixes[1].ToolTip.ToString().Contains("app:Alpha · 1 "),
                    "Removing one duplicate cannot fix both failures; preserve counts and token order");
                Click(fixes[0]);
                Check(search.Text.Trim() == "app:Pro app:\"Pro\" app:Alpha" &&
                    (int)typeof(MainWindow).GetField("_matchCount", hidden).GetValue(panel) == 2,
                    "Applying the repair must restore the advertised rows and keep both equivalent filters");
            }
            finally { snapshot.SetValue(panel, original); }
            Console.WriteLine("PASS: filter picker, counts, completion, keyboard routing and quoted tag removal");
            return 0;
        }
        finally { app.Shutdown(); }
    }
}
