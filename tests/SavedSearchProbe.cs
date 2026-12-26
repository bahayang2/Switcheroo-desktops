using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Switcheroo;

internal static class SavedSearchProbe
{
    internal static int Run(string captureDirectory = null)
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            var settings = ProbeProgram.Settings;
            settings["SavedSearches"] = "invalid";
            Theme.Apply();
            var panel = new MainWindow();
            app.MainWindow = panel;
            ProbeProgram.ShowPanel(panel);
            var search = (TextBox)panel.FindName("tb");
            var popup = (Popup)panel.FindName("FilterPopup");
            var choices = (ListBox)panel.FindName("FilterChoices");
            var tags = (WrapPanel)panel.FindName("FilterTags");
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var handler = typeof(MainWindow).GetMethod("HandleFilterKey", hidden);
            bool KeyHandled(Key key) => (bool)handler.Invoke(panel, new object[] { key, ModifierKeys.None });
            void Idle() => panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            void Type(string text)
            {
                search.Text = text;
                search.CaretIndex = text.Length;
                Idle();
            }
            void Menu() => Click((Button)panel.FindName("AddFilterButton"));
            string Label(int index)
            {
                var item = choices.Items[index];
                return (string)item.GetType().GetProperty("Label").GetValue(item);
            }
            void Capture(FrameworkElement element, string name)
            {
                if (captureDirectory == null) return;
                element.UpdateLayout();
                ProcessHighlightsProbe.SaveImage(element, Path.Combine(captureDirectory, name + ".png"));
            }
            void Dialog(int index, Action<Window> edit)
            {
                choices.SelectedIndex = index;
                bool opened = false;
                panel.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    var dialog = app.Windows.OfType<SavedSearchWindow>().Single();
                    opened = true;
                    try { edit(dialog); }
                    finally { if (dialog.IsVisible) dialog.Close(); }
                }));
                Check(KeyHandled(Key.Enter) && opened && panel.IsVisible, "Search dialog lost its owner");
                Idle();
            }

            Menu();
            Check(Label(0) == "is:pinned", "Default selection changed");
            KeyHandled(Key.Escape);
            Type("@");
            Check(!popup.IsOpen, "Invalid settings produced a picker");
            settings["SavedSearches"] = "[" + string.Join(",", Enumerable.Range(0, 64).Select(n =>
                $"{{\"Name\":\"Probe{n:D2}\",\"Query\":\"report app:editor desktop:current is:pinned\",\"DesktopIds\":[]}}")) + "]";
            for (int i = -4; i < 24; i++)
            {
                bool one = (i & 1) != 0;
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                Type(one ? "@Probe00" : "@Probe0");
                double elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Check(popup.IsOpen && choices.Items.Count == (one ? 1 : 10) && Label(0) == "@Probe00",
                    "Editing a saved-search prefix returned the wrong choices");
                if (i >= 0) Console.WriteLine($"SAVED_PICKER matches={choices.Items.Count} bytes={allocated} ms={elapsed:F3}");
            }
            settings["SavedSearches"] = "invalid";
            Type("@Probe");
            Check(!popup.IsOpen, "Invalid settings retained an earlier list");
            const string query = "report app:\"Two Words\" desktop:1 is:pinned";
            Type(query);
            Menu();
            Dialog(1, dialog =>
            {
                Check(((TextBox)dialog.FindName("Query")).Text == query, "Save lost current query");
                ((TextBox)dialog.FindName("SearchName")).Text = "Reports";
                Click((Button)dialog.FindName("Save"));
            });
            settings.Reload();
            string stored = (string)settings["SavedSearches"];
            Check(stored.Contains("Reports"), "Explicit save did not persist");
            Type("@por");
            Check(popup.IsOpen && Label(0) == "@Reports", "Name matching failed");
            var reportName = FilterControlsProbe.FirstChoiceName(choices);
            Console.WriteLine($"Saved choice name: {reportName}");
            Check(reportName == "@Reports", "Saved-search automation should expose only the label");
            ProbeProgram.LoadPanel(panel);
            Idle();
            Check(popup.IsOpen && choices.Items.Count == 1 && choices.SelectedIndex == 0 && Label(0) == "@Reports",
                "Reloading windows replaced the saved-search picker with filter choices");
            Check(KeyHandled(Key.PageDown) && popup.IsOpen && search.Text == "@por",
                "Paging a single saved search should not apply it");
            Check(KeyHandled(Key.Escape) && search.Text == "@por", "Escape replaced the search");
            Type("@");
            Check(KeyHandled(Key.Down) && KeyHandled(Key.Up) && KeyHandled(Key.Enter) &&
                search.Text == query && tags.Children.Count == 3 && !popup.IsOpen, "Keyboard apply lost filters");
            Menu();
            Idle();
            Check(Label(3) == "@Reports", "Saved search missing from filter menu");
            Capture((FrameworkElement)popup.Child, "saved-searches-popup");
            Check((string)settings["SavedSearches"] == stored, "Typing or applying persisted a query");
            KeyHandled(Key.Escape);
            search.AppendText(" ");
            ProbeProgram.LoadPanel(panel);
            Idle();
            Check(search.CanUndo && search.Text == query + " ", "Refreshing must preserve the active edit");
            typeof(MainWindow).GetMethod("HideWindow", hidden).Invoke(panel, new object[] { null });
            ProbeProgram.ShowPanel(panel);
            Idle();
            Check(search.Text == "", "New panel should start with an empty query");
            search.Undo();
            Check(search.Text == "" && !search.CanUndo && !search.CanRedo, "Undo recovered the previous panel's search");
            Type("@");
            Check(KeyHandled(Key.Enter) && search.Text == query, "Saved search unavailable after reopening");
            search.AppendText(" ");
            TitleFormatter.Anonymize = true;
            typeof(MainWindow).GetMethod("ResetSavedSearchesForPrivacy", hidden).Invoke(panel, null);
            Check(search.Text == "" && tags.Children.Count == 0 && !search.CanUndo && !search.CanRedo,
                "Edited saved query or undo history remained available in private mode");
            TitleFormatter.Anonymize = false;
            Type("fixture");
            Menu();
            Dialog(2, dialog =>
            {
                    Capture(dialog, "saved-searches-manager");
                ((TextBox)dialog.FindName("SearchName")).Text = "Pinned";
                ((TextBox)dialog.FindName("Query")).Text = "is:pinned";
                Click((Button)dialog.FindName("Save"));
            });
            settings.Reload();
            Menu();
            Check(Label(3) == "@Pinned", "Rename did not persist");
            choices.SelectedIndex = 3;
            Check(KeyHandled(Key.Enter) && search.Text == "is:pinned", "Edited query did not apply");
            TitleFormatter.Anonymize = true;
            typeof(MainWindow).GetMethod("ResetSavedSearchesForPrivacy", hidden).Invoke(panel, null);
            Check(search.Text == "", "Applied query remained visible in private mode");
            Type("@");
            Check(!popup.IsOpen, "Private mode exposed picker");
            Menu();
            Check(Label(1).StartsWith("desktop:"), "Private mode exposed saved commands");
            KeyHandled(Key.Escape);
            TitleFormatter.Anonymize = false;
            Type("fixture");
            Menu();
            Dialog(2, dialog =>
            {
                var delete = (Button)dialog.FindName("Delete");
                Click(delete);
                Check(dialog.IsVisible, "Delete skipped confirmation");
                Click(delete);
            });
            settings.Reload();
            Check((string)settings["SavedSearches"] == "[]", "Delete did not persist");
            const string pair = "[{\"Name\":\"First\",\"Query\":\"one\",\"DesktopIds\":[]}," +
                "{\"Name\":\"Second\",\"Query\":\"two\",\"DesktopIds\":[]}]";
            settings["SavedSearches"] = pair;
            Type("@");
            Check(KeyHandled(Key.Down) && choices.SelectedIndex == 1, "Could not select the second saved search");
            var source = choices.ItemsSource;
            search.AppendText("s");
            search.CaretIndex = search.Text.Length;
            Idle();
            Check(popup.IsOpen && choices.Items.Count == 2 && choices.SelectedIndex == 1 && choices.ItemsSource == source,
                $"Same matches: selected={choices.SelectedIndex}, reused={choices.ItemsSource == source}");
            Check(KeyHandled(Key.Enter) && search.Text == "two", "Enter applied the wrong saved search");
            settings["SavedSearches"] = pair.Replace("two", "updated");
            Type("@s");
            Check(KeyHandled(Key.Down) && KeyHandled(Key.Enter) && search.Text == "updated",
                "An unchanged label kept a stale saved search");
            settings["SavedSearches"] = pair;
            Type("@");
            KeyHandled(Key.Down);
            search.SelectAll();
            Check(!popup.IsOpen, "Selecting the prefix kept saved searches open");
            search.CaretIndex = search.Text.Length;
            Check(popup.IsOpen && choices.SelectedIndex == 0 && KeyHandled(Key.Escape) && !popup.IsOpen,
                "Reopening should reset selection and allow Escape");
            Type("fixture");
            Menu();
            Dialog(2, dialog =>
            {
                var entries = (ComboBox)dialog.FindName("Entries");
                var name = (TextBox)dialog.FindName("SearchName");
                var text = (TextBox)dialog.FindName("Query");
                var delete = (Button)dialog.FindName("Delete");
                Click(delete);
                name.Text = "Edited";
                text.Text = "draft";
                if (entries.IsEnabled) entries.SelectedIndex = 1;
                Check(name.Text == "Edited" && text.Text == "draft" && entries.SelectedIndex == 0,
                    $"Switching entries lost the draft: {name.Text}, {text.Text}");
                Check(!delete.IsEnabled, "Delete is still available with unsaved changes");
                Idle();
                Capture(dialog, "saved-searches-draft");
                Click((Button)dialog.FindName("Revert"));
                Check(name.Text == "First" && text.Text == "one" && entries.IsEnabled && delete.IsEnabled,
                    "Revert did not restore the entry");
                Click(delete);
                Check(dialog.IsVisible, "Revert retained a previous delete confirmation");
                entries.SelectedIndex = 1;
                Check(name.Text == "Second" && text.Text == "two", "Revert did not restore switching");
                text.Text = "two!";
                Check(!entries.IsEnabled, "A query-only edit did not protect the draft");
                text.Text = "two";
                Check(entries.IsEnabled, "Typing the original value kept the selector disabled");
                name.Text = "Unsaved";
                Check(!entries.IsEnabled, "A name-only edit did not protect the draft");
            });
            Check((string)settings["SavedSearches"] == pair, "Closing the draft modified saved data");
            string longName = new string('A', 64);
            settings["SavedSearches"] = pair.Replace("First", longName);
            Type("@AA");
            Check(FilterControlsProbe.FirstChoiceName(choices) == "@" + longName, "Automation truncated a long name");
            settings["SavedSearches"] = "[{\"Name\":\"Old\",\"Query\":\"\\\"notes desktop:1\",\"DesktopIds\":[\"" +
                Guid.NewGuid() + "\"]}]";
            Type("@Old");
            Check(popup.IsOpen, "A legacy search with an unfinished phrase disappeared");
            Dialog(0, dialog => Check(!string.IsNullOrEmpty(((TextBlock)dialog.FindName("Status")).Text),
                "Legacy search lost its binding to a deleted desktop"));
            settings["SavedSearches"] = "[{\"Name\":\"Lost\",\"Query\":\"desktop:1\",\"DesktopIds\":[\"" +
                Guid.NewGuid() + "\"]}]";
            Type("@Lost");
            Dialog(0, dialog => Check(!string.IsNullOrEmpty(((TextBlock)dialog.FindName("Status")).Text),
                "Missing desktop did not offer repair"));
            Check(search.Text == "@Lost", "Deleted desktop applied to its replacement");
            Console.WriteLine("PASS: explicit saved searches, picker, management, privacy and deleted desktop");
            return 0;
        }
        finally
        {
            TitleFormatter.Anonymize = false;
            app.Shutdown();
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
