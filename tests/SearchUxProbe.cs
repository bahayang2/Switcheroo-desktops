using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using ManagedWinapi;
using ManagedWinapi.Windows;
using Keys = System.Windows.Forms.Keys;
using Switcheroo;
using Switcheroo.Core;

internal static class SearchUxProbe
{
    internal static int Run(string directory)
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Theme.Apply();
            SmartTitleProbe.Run();
            ProbeProgram.Settings["WindowPreviewEnabled"] = false;
            var panel = new MainWindow { ShowActivated = false };
            app.MainWindow = panel;
            const string term = "LedgerDemo";
            var fixtures = new[] { term, term + " notes", "Weekly " + term, "Ledger Demo" }
                .Select(title => new Window { Title = title, Width = 240, Height = 100,
                    Content = new TextBlock { Text = title }, ShowActivated = false }).ToArray();
            foreach (var window in fixtures) window.Show();
            fixtures[1].WindowState = WindowState.Minimized;
            ProbeProgram.ShowPanel(panel, activate: false);
            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
            var handles = fixtures.Select(f => new WindowInteropHelper(f).Handle).ToArray();
            // Unrelated desktop titles can fuzzy-match even the full fixture term.
            void LimitToFixtures() => ((List<AppWindowViewModel>)Field("_unfilteredWindowList"))
                .RemoveAll(row => !handles.Contains(row.HWnd));
            LimitToFixtures();
            var search = (TextBox)panel.FindName("tb");
            var rankLabel = (TextBlock)panel.FindName("SearchRank");
            foreach (var theme in new[] { "Light", "Dark" })
            {
                ProbeProgram.Settings["Theme"] = theme;
                Theme.Apply();
                ProbeProgram.AppAssembly.GetType("Switcheroo.UiStrings")
                    .GetMethod("Apply", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { theme == "Light" ? "en" : "zh-TW" });
                var help = (Border)panel.FindName("HelpPanel");
                var popup = (System.Windows.Controls.Primitives.Popup)panel.FindName("HelpPopup");
                ((Button)panel.FindName("ShowHelpTextBlock")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                help.UpdateLayout();
                var hints = ((StackPanel)help.Child).Children.OfType<TextBlock>().Select(t => t.Text).ToArray();
                Check(popup.IsOpen && hints.Any(s => s.Contains(theme == "Light" ? "adjacent column" : "相鄰欄位")) &&
                    new[] { "Ctrl+L", "F4", "F5", "F7", "F8", "Alt+P", "Ctrl+Enter", "Ctrl+End" }.All(key => hints.Any(s => s.Contains(key))),
                    $"help explains column navigation, editing and privacy in {theme}");
                ProcessHighlightsProbe.SaveImage(help, Path.Combine(directory, $"help-{theme}.png"));
                popup.IsOpen = false;
                foreach (var query in new[] { term, term + "Unavailable", "app:Switcheroo " + term })
                {
                    search.Text = query;
                    panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    panel.UpdateLayout();
                    string state = query == term ? "match" : query.Contains(':') ? "filter" : "empty";
                    ProcessHighlightsProbe.SaveImage((FrameworkElement)panel.Content,
                        Path.Combine(directory, $"{state}-{theme}.png"));
                    Check(rankLabel.IsVisible && rankLabel.TranslatePoint(new Point(), search).X - search.ActualWidth >= 8,
                        $"The rank has a separate reading gap for {state} in {theme}");
                }
                var header = (FrameworkElement)((FrameworkElement)panel.FindName("HeaderActions")).Parent;
                var privacyButton = (ToggleButton)panel.FindName("QuickPrivacy");
                double originalWidth = panel.Width;
                privacyButton.IsChecked = true;
                foreach (var width in new[] { 760, 240 })
                {
                    panel.Width = width;
                    panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    panel.UpdateLayout();
                    ProcessHighlightsProbe.SaveImage(header, Path.Combine(directory, $"privacy-{theme}-{width}.png"));
                }
                panel.Width = originalWidth;
                privacyButton.IsChecked = false;
            }
            Console.WriteLine("PASS: captured panel states");
            object Field(string name) => typeof(MainWindow).GetField(name, hidden).GetValue(panel);
            object Call(string name, params object[] args) => typeof(MainWindow).GetMethod(name, hidden).Invoke(panel, args);
            var ranked = (List<AppWindowViewModel>)Field("_rankedMatches");
            IntPtr Selected() => (IntPtr)Call("GetSelectedWindowHandle");
            void Check(bool ok, string text)
            {
                if (!ok) throw new InvalidOperationException(text);
                Console.WriteLine("PASS: " + text);
            }

            var content = (FrameworkElement)panel.Content;
            double oldWidth = content.Width;
            var oldAlignment = content.HorizontalAlignment;
            content.HorizontalAlignment = HorizontalAlignment.Left;
            content.Width = 820;
            var tags = (WrapPanel)panel.FindName("FilterTags");
            var tagScroll = (ScrollViewer)panel.FindName("TagScroll");
            search.Text = term + string.Concat(Enumerable.Repeat(" app:Switcheroo", 21));
            panel.UpdateLayout();
            Check(tagScroll.ScrollableHeight > 0 && ranked.Count == 4, "Many filters overflow without hiding results");
            panel.Activate();
            Call("FocusSearch");
            Check(search.IsKeyboardFocused, "The long query has keyboard focus before moving its caret");
            search.CaretIndex = search.Text.Length;
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Console.WriteLine($"Caret={search.CaretIndex}/{search.Text.Length} offset={search.HorizontalOffset} gap={rankLabel.TranslatePoint(new Point(), search).X - search.ActualWidth}");
            Check(search.HorizontalOffset > 0 && rankLabel.TranslatePoint(new Point(), search).X >= search.ActualWidth + 8,
                "The end of a long query scrolls clear of the rank");
            ProcessHighlightsProbe.SaveImage(content, Path.Combine(directory, "filter-overflow.png"));
            var beforeWheel = Selected();
            ProbeProgram.WheelDown(tags.Children[0]);
            panel.UpdateLayout();
            Check(tagScroll.VerticalOffset > 0 && Selected() == beforeWheel,
                "Wheel over overflowing tags scrolls the filters without changing the active window");
            ProcessHighlightsProbe.SaveImage(content, Path.Combine(directory, "filter-scrolled.png"));
            ((Button)tags.Children[^1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(tags.Children.Count == 20, "A filter on the last row can be removed");
            search.Text = term + " app:Switcheroo";
            panel.UpdateLayout();
            ProbeProgram.WheelDown(tags.Children[0]);
            Check(Selected() != beforeWheel, "Wheel over a single row of tags still navigates windows");
            content.Width = oldWidth;
            content.HorizontalAlignment = oldAlignment;
            var desks = new[] { new VirtualDesktop(Guid.NewGuid(), "2"), new VirtualDesktop(Guid.NewGuid(), "Home") };
            Call("RebuildDesktopColumns", (object)desks);
            var ids = (Dictionary<IntPtr, Guid?>)Field("_searchDesktopIds");
            for (int i = 0; i < handles.Length; i++)
                ids[handles[i]] = desks[(i + 1) % 2].Id;
            Call("ConfigureColumnLayout");
            Call("SetActiveColumn", 0, Type.Missing, false);
            var currentDesktop = typeof(MainWindow).GetField("_currentDesktopId", hidden);
            currentDesktop.SetValue(panel, desks[0].Id);
            var monitorType = typeof(MainWindow).Assembly.GetType("Switcheroo.WindowMonitor", true);
            var layout = (Array)monitorType.GetMethod("NumberScreens", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { new[] { (new System.Drawing.Rectangle(0, 0, 1920, 1080), true),
                    (new System.Drawing.Rectangle(1920, 0, 1440, 900), false) }, null });
            var assign = typeof(AppWindowViewModel).GetMethod("SetMonitor", hidden);
            foreach (var row in ranked)
                assign.Invoke(row, new object[] { layout.GetValue(row.HWnd == handles[1] ? 1 : 0), true });
            search.Text = term + " desktop:current monitor:primary";
            Button Badge(string number)
            {
                panel.UpdateLayout();
                return AppShortcutProbe.Visuals<Button>(panel).First(b => b.Name == "MonitorFilterButton" &&
                    b.IsVisible && b.DataContext is AppWindowViewModel row && row.MonitorLabel == number);
            }
            var firstBadge = Badge("1");
            Check(firstBadge.ToolTip.ToString().Contains("1920") &&
                (bool)typeof(MainWindow).GetMethod("IsAppGroupToggle", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { firstBadge.Content }),
                "monitor badge identifies its screen and suppresses row activation");
            firstBadge.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(search.Text.Trim() == term + " desktop:current monitor:1" && ranked.Count == 1 && panel.IsVisible,
                "badge replaces the monitor without switching windows");
            Badge("1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(search.Text.Trim() == term + " desktop:current" && ranked.Count == 2,
                "repeated badge removes just the monitor");
            Check(Badge("2").ToolTip.ToString().Contains("1440"), "secondary display tooltip uses its own resolution");
            ProcessHighlightsProbe.SaveImage((FrameworkElement)panel.Content, Path.Combine(directory, "monitor-badges.png"));
            ToggleButton ScopeButton(string name) => (ToggleButton)panel.FindName(name);
            void Scope(string name) => typeof(ToggleButton).GetMethod("OnClick", hidden).Invoke(ScopeButton(name), null);
            void ToggleScope(string name) => ((IToggleProvider)new ToggleButtonAutomationPeer(ScopeButton(name))
                .GetPattern(PatternInterface.Toggle)).Toggle();
            search.Text = term + " desktop:2";
            ToggleScope("ScopeHere");
            Check(search.Text.Trim() == term + " desktop:current" && ranked.Count == 2 &&
                ranked.All(row => ids[row.HWnd] == desks[0].Id), "automation changes both the scope and visible results");
            ToggleScope("ScopeHere");
            Check(ScopeButton("ScopeHere").IsChecked == true && search.Text.Trim() == term + " desktop:current",
                "reselecting the current scope keeps it checked");
            ToggleScope("ScopeOther");
            Check(ScopeButton("ScopeHere").IsChecked == false && search.Text.Trim() == term + " desktop:other",
                "automation replaces only the desktop filter");
            ToggleScope("ScopeAll");
            Check(search.Text.Trim() == term && ranked.Count == 4 && ScopeButton("ScopeAll").IsChecked == true,
                "automation clears the scope without losing keywords");
            search.Text = term + " desktop:current desktop:2";
            Check(search.Text == term + " desktop:current desktop:2" && ScopeButton("ScopeHere").IsChecked == true,
                "syncing scope buttons preserves multiple typed desktop filters");
            search.Text = "\"" + term;
            Scope("ScopeHere");
            Check(search.Text == "desktop:current \"" + term && ranked.Count == 1 && ranked[0].HWnd == handles[1],
                "Desktop scope applies outside an unfinished phrase");
            Badge("2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(search.Text == "monitor:2 desktop:current \"" + term && ranked.Count == 1,
                "Monitor badge applies outside an unfinished phrase");
            search.Text = term + " desktop:2";
            Check(ranked.Count == 2 && ranked.All(row => ids[row.HWnd] == desks[1].Id),
                "bare desktop number selects the second column");
            search.Text = term + " desktop:\"2\"";
            Check(ranked.Count == 2 && ranked.All(row => ids[row.HWnd] == desks[0].Id),
                "quoted desktop number selects the first column named 2");
            search.Text = term + " desktop:2";
            Scope("ScopeHere");
            Check(search.Text.Trim() == term + " desktop:current" && ranked.Count == 2 &&
                ranked.All(row => ids[row.HWnd] == desks[0].Id), "current scope replaces a fixed desktop without dropping text");
            Scope("ScopeOther");
            Check(ranked.Count == 2 && ranked.All(row => ids[row.HWnd] == desks[1].Id),
                "other scope is independent of active column");
            currentDesktop.SetValue(panel, desks[1].Id);
            Call("FilterList", search.Text);
            Check(ranked.Count == 2 && ranked.All(row => ids[row.HWnd] == desks[0].Id),
                "same query follows a different desktop");
            ids[handles[1]] = null;
            Call("FilterList", search.Text);
            Check(ranked.Count == 1, "other excludes a window with no desktop ID");
            ids[handles[1]] = desks[0].Id;
            currentDesktop.SetValue(panel, null);
            Call("FilterList", search.Text);
            Check(ranked.Count == 0 && ((TextBlock)panel.FindName("ScopeUnavailable")).IsVisible,
                "unknown current desktop explains why no relative matches are offered");
            currentDesktop.SetValue(panel, desks[0].Id);
            Scope("ScopeAll");
            Check(search.Text.Trim() == term && ranked.Count == 4, "all desktops keeps ordinary search terms");
            var savedType = typeof(MainWindow).Assembly.GetType("Switcheroo.SavedSearch", true);
            object Save(string query, params VirtualDesktop[] desktops) =>
                savedType.GetMethod("Create", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { "relative", query, desktops.ToList() });
            string Resolve(object saved, params VirtualDesktop[] desktops) =>
                (string)savedType.GetMethod("Resolve", hidden).Invoke(saved, new object[] { desktops.ToList() });
            var savedScope = Save("desktop:current desktop:2", desks);
            const string numericName = "desktop:\"2\"";
            Check(Resolve(Save(numericName, desks), desks.Reverse().ToArray()) == numericName,
                "saved numeric desktop name follows its desktop after reordering");
            var oldNumber = Activator.CreateInstance(savedType, "legacy", numericName, new[] { desks[1].Id });
            Check(Resolve(oldNumber, desks) == "desktop:2", "legacy quoted positions retain the original desktop ID");
            Check(Resolve(savedScope, desks.Reverse().ToArray()) == "desktop:current desktop:1",
                "saved relative filters follow the panel while fixed filters follow IDs");
            var savedData = "[{\"Name\":\"prior\",\"Query\":\"desktop:current \\\"notes desktop:2\",\"DesktopIds\":[\"" +
                desks[1].Id + "\"]}]";
            var restored = (System.Collections.IList)savedType.GetMethod("Parse", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, [savedData]);
            Check(restored.Count == 1 &&
                Resolve(restored[0], desks.Reverse().ToArray()) == "desktop:current \"notes\" desktop:1",
                "A legacy unfinished phrase keeps its fixed desktop rather than rebinding current");
            var reserved = new VirtualDesktop(Guid.NewGuid(), "Current");
            var legacy = Activator.CreateInstance(savedType, "legacy", "desktop:current", new[] { reserved.Id });
            Check(Resolve(Save("desktop:\"Current\"", reserved), reserved) == "desktop:\"Current\"" &&
                Resolve(legacy, reserved) == "desktop:1",
                "quoted and legacy desktops named Current stay literal");
            search.Text = term;
            Check(ranked.Select(row => row.HWnd).SequenceEqual(handles) && Selected() == handles[0],
                "exact, prefix, contains, fuzzy ranking selects the other desktop");
            void CheckActiveColumn(int selected)
            {
                var columns = ((System.Collections.IEnumerable)Field("_desktopColumns")).Cast<object>().ToArray();
                for (int i = 0; i < columns.Length; i++)
                {
                    var column = columns[i];
                    object Get(string key) => column.GetType().GetProperty(key).GetValue(column);
                    bool active = i == selected;
                    var brush = panel.FindResource(active ? "ActiveColumnBrush" : "ControlBackgroundBrush");
                    Check(((Border)Get("Header")).Background == brush &&
                        ((Border)Get("HeaderIndicator")).Background == (active ? panel.FindResource("AccentBrush") : null) &&
                        (((ListBox)Get("ListBox")).Background == panel.FindResource("ActiveColumnBrush")) == active,
                        $"Only desktop {selected + 1} is highlighted: column {i + 1}");
                }
            }
            CheckActiveColumn(1);
            ProbeProgram.Settings["Theme"] = "Light";
            Theme.Apply();
            panel.UpdateLayout();
            CheckActiveColumn(1);
            ProbeProgram.Settings["Theme"] = "Dark";
            Theme.Apply();
            Call("CycleSearchResult", 1);
            Call("FilterList", term);
            CheckActiveColumn(0);
            Check(Selected() == handles[1] && ((TextBlock)panel.FindName("SearchRank")).Text == "2 / 4",
                "Tab crosses columns and refresh preserves the manual rank");
            Call("CycleSearchResult", -1);
            Call("CycleSearchResult", -1);
            Check(Selected() == handles[3], "reverse cycling wraps globally");
            var recent = (List<(IntPtr, int)>)Field("_recentForegroundWindows");
            recent.Clear();
            recent.Add((handles[1], Environment.ProcessId));
            search.Text = "Ledger";
            Check(Selected() == handles[1], "the most recently used prefix wins a tie");
            search.Text = term;
            Check(Selected() == handles[0], "editing restores the best match");
            search.Text = "notes probes " + term;
            Check(ranked.Count == 1 && Selected() == handles[1] &&
                ranked[0].FormattedTitle == "<Bold>LedgerDemo</Bold> <Bold>notes</Bold>" &&
                ranked[0].FormattedProcessTitle.Contains("<Bold>Probes</Bold>"),
                "unordered terms match across title and process with separate highlights");
            search.Text = "app:Switcheroo \"LedgerDemo\" -notes";
            Check(ranked.Count == 2 && ranked.All(row => row.HWnd == handles[0] || row.HWnd == handles[2]),
                "quoted literal, structured filter and excluded word compose");
            search.Text = "Switcheroo.\"Ledger Demo\"";
            Check(ranked.Count == 1 && Selected() == handles[3], "process.title scopes a quoted phrase");
            ProbeProgram.Settings["MaximumResultCountEnabled"] = true;
            ProbeProgram.Settings["MaximumResultCount"] = 2;
            var reads = handles.ToDictionary(h => h, _ => 0);
            IntPtr CountTitles(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
            {
                if (message == 0x000D) reads[hwnd]++;
                return IntPtr.Zero;
            }
            foreach (var h in handles) HwndSource.FromHwnd(h).AddHook(CountTitles);
            try
            {
                search.Text = $"desktop:98765 is:minimized {term}";
                var suggestions = (StackPanel)panel.FindName("FilterRepairs");
                Check(ranked.Count == 0 && suggestions.Children.Count == 1 &&
                    ((Button)suggestions.Children[0]).ToolTip.ToString().Contains("desktop:98765"),
                    "only removing the missing desktop recovers the minimized fixture");
                Check(reads.All(pair => pair.Value == (pair.Key == handles[1] ? 1 : 0)),
                    "repair queries read only recoverable window titles: " + string.Join(",", reads.Values));
                foreach (var h in handles) reads[h] = 0;
                search.Text = $"is:minimized is:restored {term}";
                Check(suggestions.Children.Count == 2 &&
                    ((Button)suggestions.Children[0]).ToolTip.ToString().Contains("is:minimized") &&
                    ((Button)suggestions.Children[1]).ToolTip.ToString().Contains("is:restored") &&
                    reads.Values.All(count => count == 1),
                    "alternate repairs preserve query order and read each possible title once");
                foreach (var h in handles) reads[h] = 0;
                search.Text = "app:Switcheroo";
                Check(ranked.Count == 2 && ranked[0].HWnd == handles[1], "filter-only results keep recent-first ordering");
                Check(reads.All(pair => pair.Value == (ranked.Any(row => row.HWnd == pair.Key) ? 1 : 0)),
                    "filter-only query reads just visible native titles: " + string.Join(",", reads.Values));
                foreach (var h in handles) reads[h] = 0;
                TitleFormatter.Anonymize = true;
                Call("FilterList", search.Text);
                Check(reads.Values.All(count => count == 0) && ranked.Count == 2,
                    "anonymous filter-only query does not read native titles");
                var substitute = ranked[0].FormattedTitle;
                search.Text = $"\"{substitute}\"";
                Check(ranked.Any(row => row.FormattedTitle == $"<Bold>{substitute}</Bold>"),
                    "anonymous queries highlight the displayed substitute");
                search.Text = $"\"{term}\"";
                Check(ranked.Count == 0 && reads.Values.All(count => count == 0),
                    "anonymous keyword searches do not match or read real titles");
            }
            finally
            {
                TitleFormatter.Anonymize = false;
                foreach (var h in handles) HwndSource.FromHwnd(h).RemoveHook(CountTitles);
            }
            search.Text = term;
            var more = (Button)panel.FindName("ShowRemainingButton");
            Check(more.IsVisible && ranked.Count == 2, "first page and expansion action are visible");
            Call("ShowJumpHints", true);
            Check(ranked[0].ShortcutLabel == "Ctrl+1" && ranked[1].ShortcutLabel == "Ctrl+2",
                "jump labels use the displayed global ranks");
            panel.UpdateLayout();
            ProcessHighlightsProbe.SaveImage((FrameworkElement)panel.Content, Path.Combine(directory, "limited.png"));
            Call("ShowJumpHints", false);
            Check(ranked.All(row => row.ShortcutLabel == null), "releasing Ctrl removes jump hints");
            Call("ShowFilterChoices", (object)null);
            var choices = ((ListBox)panel.FindName("FilterChoices")).Items.Cast<object>().ToArray();
            int CountFor(string token)
            {
                var option = choices.Single(item => (string)item.GetType().GetProperty("Token").GetValue(item) == token);
                return (int)option.GetType().GetProperty("Count").GetValue(option);
            }
            Check(CountFor("desktop:1") == 2 && CountFor("desktop:2") == 2,
                "candidate counts include the full text matches before the display cap");
            Check(CountFor("desktop:current") == 2 && CountFor("desktop:other") == 2,
                "dynamic desktop suggestions include counts before the cap");
            Check(CountFor("is:minimized") == 1 && CountFor("is:restored") == 3,
                "minimized counts include the full result set before pagination");
            ((System.Windows.Controls.Primitives.Popup)panel.FindName("FilterPopup")).IsOpen = false;
            Call("CycleSearchResult", 1);
            Call("CycleSearchResult", 1);
            Check(Selected() == handles[2] && ranked.Count == 4 && !more.IsVisible, "Tab crosses the page boundary");
            search.Text = "Ledger";
            var before = Selected();
            Check(ranked.Count == 2, "editing resets expansion");
            more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(ranked.Count == 4 && Selected() == before, "expand all retains the selected window");
            search.Text = term;
            Call("CycleSearchResult", -1);
            Check(Selected() == handles[3], "reverse Tab reaches the last hidden result");
            recent.Clear();
            search.Text = "app:Switcheroo \"edger\"";
            var firstPage = ranked.Select(row => row.HWnd).ToArray();
            Check(firstPage.Length == 2, "tied results fill the first page");
            Call("CycleSearchResult", 1);
            Call("CycleSearchResult", 1);
            Check(ranked.Count == 4 && ranked.Take(2).Select(row => row.HWnd).SequenceEqual(firstPage) &&
                !firstPage.Contains(Selected()) && Selected() == ranked[2].HWnd,
                "Tab keeps the first page stable and reaches a new tied result");
            search.Text = term;
            Call("CycleSearchResult", 1);
            Check(Selected() == handles[1], "second result selected before a title change");
            fixtures[1].Title = "No longer matches";
            Call("CycleSearchResult", 1);
            Check(ranked.Count == 3 && Selected() == handles[2],
                "Tab reaches the next result when the last visible title stops matching");
            fixtures[1].Title = term + " notes";
            search.Text = "app:Switcheroo " + term;
            fixtures[0].Title = "No longer matches";
            Call("CycleSearchResult", -1);
            Check(ranked.Count == 3 && Selected() == handles[3],
                "reverse Tab wraps when the first visible title stops matching");
            fixtures[0].Title = term;
            search.Text = "app:Switcheroo " + term + " desktop:98765";
            var repairs = (StackPanel)panel.FindName("FilterRepairs");
            panel.UpdateLayout();
            Check(repairs.Children.Count == 1 && repairs.IsVisible, "only actionable filter repairs are offered");
            ProcessHighlightsProbe.SaveImage((FrameworkElement)panel.Content, Path.Combine(directory, "repair.png"));
            Check(search.Focus(), "search box can receive caret input for empty results");
            var repair = repairs.Children[0];
            foreach (var h in handles)
            {
                reads[h] = 0;
                HwndSource.FromHwnd(h).AddHook(CountTitles);
            }
            try
            {
                search.CaretIndex = search.Text.IndexOf(term, StringComparison.Ordinal) + 2;
                search.Select(search.CaretIndex, 1);
                Check(reads.Values.Sum() == 0 && repairs.Children[0] == repair,
                    $"caret edits preserve repairs without native reads: {reads.Values.Sum()}");
            }
            finally
            {
                foreach (var h in handles) HwndSource.FromHwnd(h).RemoveHook(CountTitles);
            }
            ((Button)repairs.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(search.Text.Trim() == "app:Switcheroo " + term && ranked.Count == 2 && (int)Field("_matchCount") == 4,
                "repair keeps unrelated terms, restores matches and respects display cap");
            ProbeProgram.Settings["MaximumResultCountEnabled"] = false;
            search.Text = term;
            var preference = ranked.Single(row => row.HWnd == handles[2]);
            search.Text = term + " app:Switcheroo is:minimized desktop:current";
            Check(ranked.Count == 1 && Selected() == handles[1] && fixtures[1].WindowState == WindowState.Minimized,
                "minimized filter combines with desktop and process without restoring the window");
            fixtures[1].WindowState = WindowState.Normal;
            search.Clear();
            LimitToFixtures();
            search.Text = term + " is:restored";
            Check(ranked.Count == 4 && ranked.All(row => !row.IsMinimized), "refresh recognizes restored windows");
            preference = ranked.Single(row => row.HWnd == handles[2]);
            Call("SetWindowPreference", preference, true, "WorkBudget");
            fixtures[2].Title = "Title changed";
            search.Clear();
            search.Text = "changed workbudget";
            Check(ranked.Count == 1 && ranked[0].FormattedTitle == "<Bold>WorkBudget</Bold> — Title <Bold>changed</Bold>",
                "alias and title are both searchable and highlighted");
            search.Text = "is:pinned WorkBudget";
            Check(ranked.Count == 1 && Selected() == handles[2] && ranked[0].FormattedTitle.Contains("Title changed"),
                "a pin and alias survive a title change and reload");
            TitleFormatter.Anonymize = true;
            Call("FilterList", search.Text);
            Check(ranked.Count == 0, "anonymous mode excludes alias searches");
            TitleFormatter.Anonymize = false;
            search.Text = "app:Switcheroo";
            Call("SelectSearchResult", ranked.Single(row => row.HWnd == handles[2]));
            fixtures[2].Close();
            panel.Opacity = 0;
            Call("Switch", false, false);
            Check(panel.IsVisible && panel.Opacity == 1 && search.Text == "app:Switcheroo" && Selected() != IntPtr.Zero &&
                ranked.All(row => row.HWnd != handles[2]), "stale Enter restores the panel, query and next valid selection");
            search.Clear();
            Check(((System.Collections.IDictionary)Field("_windowPreferences")).Count == 0,
                "closed windows release temporary preferences");
            fixtures[0].Title = "ControlTitle & notes\u0001";
            search.Text = "ControlTitle";
            Check(ranked.Single(row => row.HWnd == handles[0]).FormattedTitle == fixtures[0].Title,
                "native title with an XML control character remains searchable as plain text");
            fixtures[0].Title = "Cafe\u0301 👩‍💻";
            search.Text = "e 💻";
            Check(ranked.Single(row => row.HWnd == handles[0]).FormattedTitle == "Caf<Bold>e\u0301</Bold> <Bold>👩‍💻</Bold>",
                "partial accent and emoji matches highlight entire graphemes");
            fixtures[0].Title = "README.md - github.com - v9.3.1.14";
            fixtures[1].Title = "Switcheroo.notes";
            fixtures[3].Title = "notes";
            search.Text = "fresh";
            search.Clear();
            foreach (var text in new[] { "README.md", "app:Switcheroo README.md", "github.com", "v9.3.1.14", "README.md -draft" })
            {
                search.Text = text;
                Check(ranked.Any(row => row.HWnd == handles[0]), $"literal dotted search: {text}");
            }
            search.Text = "Switcheroo.notes";
            Check(Selected() == handles[1] && ranked.Count(row => row.HWnd == handles[1]) == 1 &&
                ranked.Any(row => row.HWnd == handles[3]), "literal first, process.title retained, no duplicate");
            search.Text = "Switcheroo.notes -SwitcherooUnknown";
            var stale = ranked.FindIndex(row => row.HWnd == handles[3]);
            Check(stale >= 0 && stale < 10, "owned fixture has a jump position");
            fixtures[3].Close();
            Call("JumpToRank", stale + 1);
            Check(panel.IsVisible && ranked.All(row => row.HWnd != handles[3]), "stale jump never activates a replacement");
            // Drain any deactivation from the fixture manipulations before sending real keys.
            ProbeProgram.ShowPanel(panel, activate: false);
            search.Text = "README.md";
            Check(Selected() == handles[0], "jump target is a fixture");
            var panelHandle = new WindowInteropHelper(panel).Handle;
            AppShortcutProbe.ActivateFixture(panel, panelHandle);
            search.Focus();
            Check(SystemWindow.ForegroundWindow.HWnd == panelHandle && search.IsKeyboardFocused &&
                System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.None,
                "only the owned panel receives the jump chord");
            var control = new KeyboardKey(Keys.LControlKey);
            var shift = new KeyboardKey(Keys.LShiftKey);
            void Press(Keys key, bool reverse = false)
            {
                Check(SystemWindow.ForegroundWindow.HWnd == panelHandle, $"panel owns {key}");
                var stroke = new KeyboardKey(key);
                if (reverse) shift.Press();
                try { stroke.Press(); stroke.Release(); }
                finally { if (reverse) shift.Release(); }
                panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            }
            void Ctrl(Keys key, bool withShift = false)
            {
                control.Press();
                try { Press(key, withShift); }
                finally { control.Release(); }
            }
            void SaveChord(Action<SavedSearchWindow> edit = null, bool manage = false)
            {
                bool opened = false;
                var text = search.Text;
                panel.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    var dialog = app.Windows.OfType<SavedSearchWindow>().SingleOrDefault();
                    if (dialog == null) return;
                    opened = true;
                    try
                    {
                        Check(((ComboBox)dialog.FindName("Entries")).IsVisible == manage, "correct saved search editor mode");
                        if (!manage)
                            Check(((TextBox)dialog.FindName("Query")).Text == text, "Ctrl+S keeps the current query");
                        edit?.Invoke(dialog);
                    }
                    finally { if (dialog.IsVisible) dialog.Close(); }
                }));
                Ctrl(Keys.S, manage);
                panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Check(opened == (edit != null) && panel.IsVisible && search.IsKeyboardFocused && search.Text == text,
                    $"Ctrl+{(manage ? "Shift+" : "")}S opened={opened}, expected={edit != null}, " +
                    $"visible={panel.IsVisible}, focused={search.IsKeyboardFocused}, sameText={search.Text == text}, " +
                    $"panelForeground={SystemWindow.ForegroundWindow.HWnd == panelHandle}");
            }
            search.Text = " ";
            SaveChord();
            SaveChord(manage: true);
            search.Text = "README.md";
            SaveChord(dialog =>
            {
                ProcessHighlightsProbe.SaveImage(dialog, Path.Combine(directory, "quick-save.png"));
                ((TextBox)dialog.FindName("SearchName")).Text = "Readme";
                ((Button)dialog.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!dialog.IsVisible, "Ctrl+S saves a new search");
            });
            ProbeProgram.Settings.Reload();
            var saved = (string)ProbeProgram.Settings["SavedSearches"];
            Check(saved.Contains("Readme"), "Ctrl+S persists a named search");
            search.Clear();
            SaveChord(dialog =>
            {
                Check(((TextBox)dialog.FindName("SearchName")).Text == "Readme" &&
                    ((TextBox)dialog.FindName("Query")).Text == "README.md", "Ctrl+Shift+S loads the saved search");
                ProcessHighlightsProbe.SaveImage(dialog, Path.Combine(directory, "quick-manage.png"));
            }, manage: true);
            search.Text = "README.md";
            SaveChord(dialog =>
            {
                ((TextBox)dialog.FindName("SearchName")).Text = "readme";
                ((Button)dialog.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(dialog.IsVisible && ((TextBlock)dialog.FindName("Status")).Text.Length > 0,
                    "Ctrl+S rejects duplicate names");
            });
            Check((string)ProbeProgram.Settings["SavedSearches"] == saved, "cancel preserves saved searches");
            ProbeProgram.Settings["SavedSearches"] = "[" + string.Join(",", Enumerable.Range(1, 64)
                .Select(n => $"{{\"Name\":\"{n}\",\"Query\":\"test\",\"DesktopIds\":[]}}")) + "]";
            SaveChord();
            ProbeProgram.Settings["SavedSearches"] = saved;
            Press(Keys.F8);
            Check(TitleFormatter.Anonymize, "privacy enabled before save shortcut");
            SaveChord();
            SaveChord(manage: true);
            Press(Keys.F8);
            var alt = new KeyboardKey(Keys.LMenu);
            var privacy = new KeyboardKey(Keys.P);
            var privacyToggle = (ToggleButton)panel.FindName("QuickPrivacy");
            alt.Press();
            try
            {
                try
                {
                    privacy.Press();
                    panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    Check(TitleFormatter.Anonymize && privacyToggle.IsChecked == true &&
                        ranked.Count == 0 && SystemWindow.ForegroundWindow.HWnd == panelHandle,
                        "Alt+P masks the title and removes the real-title match");
                    privacy.Press();
                    panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    Check(TitleFormatter.Anonymize && ranked.Count == 0, "holding Alt+P keeps titles masked");
                }
                finally { privacy.Release(); }
                Press(Keys.P);
                Check(!TitleFormatter.Anonymize && privacyToggle.IsChecked == false &&
                    Selected() == handles[0], "a new Alt+P press restores the match");
            }
            finally { alt.Release(); }
            bool composing = false, canceled = false;
            void TrackComposition(object sender, System.Windows.Input.KeyEventArgs e)
            {
                composing |= e.ImeProcessedKey == System.Windows.Input.Key.C;
                canceled |= e.ImeProcessedKey == System.Windows.Input.Key.Escape;
            }
            search.Text = "README.md ";
            search.CaretIndex = search.Text.Length;
            search.PreviewKeyDown += TrackComposition;
            Press(Keys.C);
            if (composing)
            {
                Press(Keys.Escape);
                Check(canceled && panel.IsVisible && search.IsKeyboardFocused && search.Text == "README.md ",
                    $"IME Escape cancels composition without dismissing search (IME={canceled}, visible={panel.IsVisible})");
            }
            else
                Console.WriteLine("SKIP: active keyboard did not start IME composition");
            search.PreviewKeyDown -= TrackComposition;
            string beforePreview = search.Text;
            var beforeSelection = Selected();
            ProbeProgram.Settings["WindowPreviewEnabled"] = true;
            Press(Keys.F7);
            Check((bool)Field("_previewPaused") && search.IsKeyboardFocused && search.Text == beforePreview &&
                Selected() == beforeSelection, "F7 pauses previews without changing the active search");
            Press(Keys.F7);
            Check(!(bool)Field("_previewPaused"), "F7 resumes previews");
            ProbeProgram.Settings["WindowPreviewEnabled"] = false;
            Call("UpdateWindowPreview");
            search.Text = "README.md desktop:98765";
            search.CaretIndex = search.Text.Length;
            var helpPopup = (System.Windows.Controls.Primitives.Popup)panel.FindName("HelpPopup");
            Press(Keys.F1);
            Check(helpPopup.IsOpen, "F1 opens keyboard help");
            Press(Keys.Escape);
            Check(!helpPopup.IsOpen && panel.IsVisible && search.Text == "README.md desktop:98765",
                "Escape closes help without dismissing the panel or clearing the query");
            var completionPopup = (System.Windows.Controls.Primitives.Popup)panel.FindName("FilterPopup");
            search.Text = "README.md";
            search.CaretIndex = search.Text.Length;
            Press(Keys.F4);
            Check(completionPopup.IsOpen && search.IsKeyboardFocused && search.Text == "README.md",
                "F4 opens the filter menu without changing keywords or focus");
            Press(Keys.F4);
            Check(!completionPopup.IsOpen && search.Text == "README.md" && panel.IsVisible,
                "F4 closes the filter menu without applying a choice");
            Press(Keys.F4);
            Press(Keys.Enter);
            Check(!completionPopup.IsOpen && search.Text.Trim() == "README.md is:pinned" && panel.IsVisible,
                "F4 then Enter applies the first filter without switching windows");
            search.Text = "desktop:";
            search.CaretIndex = search.Text.Length;
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            int opened = 0, closed = 0;
            completionPopup.Opened += (_, _) => opened++;
            completionPopup.Closed += (_, _) => closed++;
            var source = PresentationSource.FromVisual(completionPopup.Child);
            Check(completionPopup.IsOpen && source != null && search.IsKeyboardFocused, "Desktop completion has a visible source");
            Press(Keys.C);
            Check(search.Text.Equals("desktop:c", StringComparison.OrdinalIgnoreCase) && completionPopup.IsOpen &&
                source == PresentationSource.FromVisual(completionPopup.Child) && opened == 0 && closed == 0,
                $"Typing a longer prefix keeps the popup open (opened={opened}, closed={closed})");
            // Finish any IME composition before replacing the search text programmatically.
            Press(Keys.Space);
            Press(Keys.F1);
            Check(helpPopup.IsOpen && !completionPopup.IsOpen, "Help opens after finishing the prefix");
            search.Text = "desktop:";
            search.CaretIndex = search.Text.Length;
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Check(completionPopup.IsOpen, "Typing desktop: while help is open shows completion");
            Check(!helpPopup.IsOpen, "Starting a filter completion replaces help");
            Press(Keys.F1);
            Check(helpPopup.IsOpen && !completionPopup.IsOpen, "F1 replaces the completion popup");
            Press(Keys.Escape);
            Check(!helpPopup.IsOpen && !completionPopup.IsOpen && panel.IsVisible && search.Text == "desktop:",
                $"One Escape dismisses the only popup and preserves the query (help={helpPopup.IsOpen}, " +
                $"completion={completionPopup.IsOpen}, panel={panel.IsVisible}, unchanged={search.Text == "desktop:"})");
            search.Text = "README.md desktop:98765";
            search.CaretIndex = search.Text.Length;
            var emptyClear = (Button)panel.FindName("EmptyClearButton");
            Press(Keys.Tab, reverse: true);
            Check(emptyClear.IsKeyboardFocused, "reverse Tab starts on clear search");
            Press(Keys.Tab);
            Check(repairs.IsKeyboardFocusWithin, "Tab wraps to the first repair");
            ProcessHighlightsProbe.SaveImage((FrameworkElement)panel.Content, Path.Combine(directory, "repair-focus.png"));
            Press(Keys.Enter);
            Check(search.IsKeyboardFocused && search.Text.Trim() == "README.md" && Selected() == handles[0],
                "Enter applies a keyboard repair without switching");
            Press(Keys.Tab);
            Check(search.IsKeyboardFocused && Selected() == handles[0], "Tab returns to the ranked results");
            search.Text = "NoMatchingFixture12345";
            search.CaretIndex = search.Text.Length;
            Press(Keys.Tab);
            Check(emptyClear.IsKeyboardFocused, "zero results without repair offer clear search");
            Ctrl(Keys.A);
            Check(search.IsKeyboardFocused && search.SelectedText == "NoMatchingFixture12345",
                "Ctrl+A from an empty action selects the query");
            search.CaretIndex = search.Text.Length;
            Press(Keys.Tab);
            Press(Keys.Back);
            Check(search.IsKeyboardFocused && search.Text == "NoMatchingFixture1234",
                "Backspace on an empty action edits the query once");
            Press(Keys.Tab);
            Ctrl(Keys.Z);
            Check(search.IsKeyboardFocused && search.Text == "NoMatchingFixture12345",
                "Ctrl+Z from an empty action restores the character");
            Press(Keys.Tab);
            Ctrl(Keys.Y);
            Check(search.IsKeyboardFocused && search.Text == "NoMatchingFixture1234",
                "Ctrl+Y from an empty action reapplies the deletion");
            search.Undo();
            Check(search.Text == "NoMatchingFixture12345", "Undo restores the character removed from an empty action");
            search.Select(17, 5);
            Press(Keys.Tab);
            Press(Keys.Delete);
            Check(search.IsKeyboardFocused && search.Text == "NoMatchingFixture",
                "Delete on an empty action removes the selected text");
            search.Undo();
            Check(search.Text == "NoMatchingFixture12345", "Undo restores the removed selection");
            search.Text = "NoMatchingFixture12345 extra";
            search.CaretIndex = search.Text.Length;
            Press(Keys.Tab);
            Ctrl(Keys.Back);
            Check(search.IsKeyboardFocused && search.Text.TrimEnd() == "NoMatchingFixture12345",
                "Ctrl+Backspace from an empty action removes the previous word");
            search.Text = "extra NoMatchingFixture12345";
            search.CaretIndex = 0;
            Press(Keys.Tab);
            Ctrl(Keys.Delete);
            Check(search.IsKeyboardFocused && search.Text.TrimStart() == "NoMatchingFixture12345",
                "Ctrl+Delete from an empty action removes the next word");
            search.Text = "NoMatchingFixture12345";
            search.CaretIndex = search.Text.Length;
            Press(Keys.Tab);
            Press(Keys.X);
            Check(search.IsKeyboardFocused && search.Text.Equals("NoMatchingFixture12345x", StringComparison.OrdinalIgnoreCase),
                "typing from an empty action returns to the query without losing the first character");
            Press(Keys.Tab);
            Press(Keys.Enter);
            Check(search.IsKeyboardFocused && search.Text == "", "keyboard clear restores the full list");
            const string trailingFilter = "Ledger desktop:current report monitor:1";
            search.Text = trailingFilter;
            search.CaretIndex = search.Text.Length;
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Check(completionPopup.IsOpen, "A final monitor token offers completions before Ctrl+L");
            Ctrl(Keys.L);
            Check(!completionPopup.IsOpen && search.IsKeyboardFocused && search.SelectedText == "Ledger report" &&
                search.Text == "desktop:current monitor:1 Ledger report",
                "Ctrl+L dismisses completions and preserves both filter tokens");
            Ctrl(Keys.Z);
            Check(search.Text == trailingFilter, "Undo restores original filter positions after Ctrl+L");
            search.Text = "file app:\"Two Words\" -draft desktop:current \"more text\"";
            Ctrl(Keys.L);
            Check(search.SelectedText == "file -draft \"more text\"", "Ctrl+L selects only interleaved keywords");
            search.SelectedText = "新搜尋";
            Check(search.Text == "app:\"Two Words\" desktop:current 新搜尋", "replacement keeps both filters");
            ((Button)panel.FindName("ClearSearchButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(search.Text == "app:\"Two Words\" desktop:current " && search.IsKeyboardFocused,
                "clearing keywords keeps quoted filters and focus");
            panel.UpdateLayout();
            ProcessHighlightsProbe.SaveImage((FrameworkElement)panel.Content, Path.Combine(directory, "clear-keywords.png"));
            ((Button)panel.FindName("ClearAllFilters")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(search.Text == "" && search.IsKeyboardFocused, "clear all resets the search");
            panel.UpdateLayout();
            var actions = (Button)panel.FindName("WindowActionsButton");
            Check(!rankLabel.IsVisible && Math.Abs(actions.TranslatePoint(new Point(), search).X - search.ActualWidth) <= 1,
                "An empty query reclaims the rank and clear-button width");
            search.Text = "README.md";
            var left = new KeyboardKey(Keys.Left);
            search.Text = "README.md project";
            search.CaretIndex = search.Text.Length;
            control.Press();
            try
            {
                shift.Press();
                try { left.Press(); left.Release(); }
                finally { shift.Release(); }
            }
            finally { control.Release(); }
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Check(search.SelectedText == "project", "Ctrl+Shift+Left selects a word in the search box");
            search.Text = "README.md";
            Check(Selected() == handles[0] && SystemWindow.ForegroundWindow.HWnd == panelHandle,
                "word selection leaves the search panel active");
            var digit = new KeyboardKey(Keys.D1);
            control.Press();
            try
            {
                digit.Press();
                digit.Release();
            }
            finally { control.Release(); }
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Check(!panel.IsVisible, "quick jump dismisses the search panel");
            Check(SystemWindow.ForegroundWindow.HWnd == handles[0], "Ctrl+1 activates the matching fixture");
            return 0;
        }
        finally { app.Shutdown(); }
    }
}
