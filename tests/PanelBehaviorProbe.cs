using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

internal static class PanelBehaviorProbe
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int failures;

    internal static int Run(string settingsPath, bool benchmark, string captureDirectory = null, bool twoColumn = false)
    {
        try
        {
            var asm = ProbeProgram.AppAssembly;
            var appType = asm.GetType("Switcheroo.App", true);
            var app = (Application)Activator.CreateInstance(appType);
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            appType.GetMethod("InitializeComponent").Invoke(app, null);
            asm.GetType("Switcheroo.Theme", true).GetMethod("Apply").Invoke(null, null);
            var type = asm.GetType("Switcheroo.MainWindow", true);
            var window = (Window)Activator.CreateInstance(type);
            window.ShowActivated = false;
            window.Topmost = false;
            Drain(window);
            var core = Type.GetType("Switcheroo.Core.MonitorInfo, Switcheroo.Core", true);
            var monitor = core.Assembly.GetType("Switcheroo.Core.MonitorHelper", true)
                .GetMethod("GetMonitorFromCursor").Invoke(null, null);
            var center = type.GetMethod("CenterWindow", Hidden, null, new[] { core }, null);
            var desktops = ((IEnumerable)type.GetField("_desktopColumns", Hidden).GetValue(window)).Cast<object>().ToArray();
            var columns = desktops.Select(c => (ListBox)c.GetType().GetProperty("ListBox").GetValue(c, null)).ToArray();
            int activeIndex = Array.FindIndex(columns, c => c.Items.Count > 2);
            if (activeIndex < 0) throw new InvalidOperationException("Need a desktop with at least three windows");
            var list = columns[activeIndex];
            var active = type.GetMethod("SetActiveColumn", Hidden);
            var focus = Enum.Parse(type.GetNestedType("InitialFocus", BindingFlags.NonPublic), "NextItem");
            active.Invoke(window, new[] { (object)activeIndex, focus, false });
            center.Invoke(window, new[] { monitor });
            if (benchmark)
            {
                BenchmarkSearch(window, list, desktops[activeIndex]);
                app.Shutdown();
                return 0;
            }
            var layoutTimer = System.Diagnostics.Stopwatch.StartNew();
            window.Show();
            window.Opacity = 1;
            window.UpdateLayout();
            Drain(window);
            if (twoColumn)
            {
                CheckTwoColumnLayout(window, list);
                CheckEmptyDesktopLayout(window, center, monitor, focus);
                window.Hide();
                CheckOptionsLayout(asm);
                app.Shutdown();
                return failures == 0 ? 0 : 2;
            }
            CheckFormattedSearchText(asm);
            var border = (Border)window.FindName("Border");
            double expected = (int)core.GetProperty("Height").GetValue(monitor, null) * 0.8;
            var baseline = list.Items.Cast<object>().ToArray();
            Console.WriteLine("OPEN rows={0} ms={1}", baseline.Length, layoutTimer.ElapsedMilliseconds);
            CheckHeight(window, border, expected, "normal");
            var wheel = type.GetMethod("MainWindow_PreviewMouseWheel", Hidden);
            list.SelectedIndex = 0;
            Wheel(window, wheel, 360);
            Check(list.SelectedIndex == 0, "wheel stops at first item");
            list.SelectedIndex = list.Items.Count - 1;
            Wheel(window, wheel, -360);
            Check(list.SelectedIndex == list.Items.Count - 1, "wheel stops at last item");
            list.SelectedIndex = 0;
            Wheel(window, wheel, -360);
            Check(list.SelectedIndex > 0, "wheel advances within the list");
            type.GetMethod("NextItem", Hidden).Invoke(window, null);
            list.SelectedIndex = list.Items.Count - 1;
            type.GetMethod("NextItem", Hidden).Invoke(window, null);
            Check(list.SelectedIndex == 0, "keyboard still cycles");

            var toggle = type.GetMethod("ContextMenu_PinUnpin", Hidden);
            var search = (TextBox)window.FindName("tb");
            var sample = list.Items.Cast<object>().Reverse().First(w =>
                !string.IsNullOrWhiteSpace(ProcessName(w)) &&
                !StringComparer.OrdinalIgnoreCase.Equals(ProcessName(w), ProcessName(list.Items[0])));
            var before = list.Items.Cast<object>().ToArray();
            list.SelectedItem = sample;
            CheckHighlightButtons(window, list, sample, captureDirectory);
            CheckIndependentHighlights(window, columns);
            CheckRenderedRows(window, list, "before Pin");
            ToggleThroughPopup(window, list, sample);
            Check(window.IsVisible && window.Opacity == 1 && columns.Contains(list),
                "Pin keeps the live panel and its desktop list");
            Check(list.Items.Cast<object>().OrderBy(Handle).SequenceEqual(before.OrderBy(Handle)),
                "Pin preserves visible window objects");
            var pinned = list.Items.Cast<object>().First(w => Handle(w) == Handle(sample));
            Check(IsPinned(pinned), "Pin updates the row");
            Check(ReferenceEquals(list.SelectedItem, sample), "Pin keeps the same selected window");
            CheckRenderedRows(window, list, "after Pin");
            Toggle(window, toggle, pinned);
            var unpinned = list.Items.Cast<object>().First(w => Handle(w) == Handle(sample));
            Check(!IsPinned(unpinned), "Unpin updates the row");
            Check(ReferenceEquals(list.SelectedItem, sample), "Unpin keeps the same selected window");
            CheckRenderedRows(window, list, "after Unpin");

            list.SelectedItem = unpinned;
            search.Text = ProcessName(unpinned);
            FinishLayout(window);
            var filtered = columns.SelectMany(c => c.Items.Cast<object>()).ToArray();
            Check(filtered.Any(x => ReferenceEquals(x, unpinned)), "live search includes selected app");
            Check(ReferenceEquals(list.SelectedItem, unpinned), "live search keeps the selected window when it still matches");
            string query = search.Text;
            ToggleThroughPopup(window, list, unpinned);
            Check(window.IsVisible && window.Opacity == 1 && search.Text == query,
                "real menu click keeps a visible panel and the search query");
            Check(columns.SelectMany(c => c.Items.Cast<object>()).OrderBy(Handle).SequenceEqual(filtered.OrderBy(Handle)),
                "real menu click retains the matching window objects");
            Check(IsPinned(unpinned), "real menu click pins within search results");
            ToggleThroughPopup(window, list, unpinned);
            Check(window.IsVisible && window.Opacity == 1 && !IsPinned(unpinned) && search.Text == query,
                "real Unpin menu click stays open and retains the search");
            search.Text = string.Empty;
            FinishLayout(window);

            CheckScrolledPin(window, list, desktops[activeIndex], unpinned);

            // Reuse live window rows to exercise the production virtualization and scrollbar template.
            var items = (IList)list.ItemsSource;
            items.Clear();
            items.Add(baseline[0]);
            center.Invoke(window, new[] { monitor });
            FinishLayout(window);
            CheckHeight(window, border, expected, "one row");
            var getScroll = type.GetMethod("GetScrollViewer", BindingFlags.Static | BindingFlags.NonPublic);
            var scroll = (ScrollViewer)getScroll.Invoke(null, new object[] { list });
            Check(scroll != null && scroll.ComputedVerticalScrollBarVisibility != Visibility.Visible,
                "short list hides the vertical scrollbar");
            layoutTimer.Restart();
            for (int i = 0; i < 250; i++)
            {
                var vmType = baseline[i % baseline.Length].GetType();
                var appWindow = vmType.GetProperty("AppWindow").GetValue(baseline[i % baseline.Length], null);
                items.Add(Activator.CreateInstance(vmType, appWindow));
            }
            center.Invoke(window, new[] { monitor });
            FinishLayout(window);
            CheckHeight(window, border, expected, "overflow");
            Console.WriteLine("POPULATE rows={0} ms={1}", list.Items.Count, layoutTimer.ElapsedMilliseconds);
            Check(scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible && scroll.ScrollableHeight > 0,
                "overflow displays a scrollable vertical scrollbar");
            scroll.ScrollToBottom();
            FinishLayout(window);
            Check(scroll.VerticalOffset > 0 && Math.Abs(scroll.VerticalOffset - scroll.ScrollableHeight) < 1,
                "scrollbar can reach the bottom");
            CheckRejectedWindowEdits(window, list, baseline[0], settingsPath);
            window.Hide();
            CheckOptionsLayout(asm);
            app.Shutdown();
            Console.WriteLine("PANEL_BEHAVIOR_FAILURES=" + failures);
            return failures == 0 ? 0 : 2;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static void CheckTwoColumnLayout(Window window, ListBox list)
    {
        const string setting = "TwoColumnLayout";
        var settings = ProbeProgram.Settings;
        var originals = list.Items.Cast<object>().ToArray();
        var scroll = Descendants<ScrollViewer>(list).First();
        scroll.ScrollToTop();
        FinishLayout(window);
        Check(Tile(0).X == Tile(1).X && Tile(0).Y < Tile(1).Y, "single column is the default");

        SetOption(true, "Cancel");
        Check(!(bool)settings[setting], "Cancel leaves single-column mode unchanged");
        SetOption(true, "Ok");
        settings.Reload();
        Check((bool)settings[setting], "two-column mode persists after settings reload");
        FinishLayout(window);
        Check(Tile(0).Y == Tile(1).Y && Tile(0).X < Tile(1).X &&
              Tile(2).X == Tile(0).X && Tile(2).Y > Tile(0).Y,
            "two-column mode fills the first row left to right and starts the next row");
        Check(list.Items.Cast<object>().SequenceEqual(originals), "layout leaves window order unchanged");
        var originalSource = list.ItemsSource;
        list.ItemsSource = originals.Take(3).ToArray();
        FinishLayout(window);
        Check(scroll.ScrollableHeight == 0 && Math.Abs(Tile(2).Y - Tile(0).Y - 42) < 1,
            "two-column rows stay 42 DIP when only three windows are shown");
        list.ItemsSource = originalSource;
        FinishLayout(window);
        list.SelectedIndex = 0;
        window.GetType().GetMethod("NextItem", Hidden).Invoke(window, null);
        Check(list.SelectedIndex == 1, "keyboard cycling reaches the right-hand window next");

        var search = (TextBox)window.FindName("tb");
        Check(Descendants<TextBox>(window).SequenceEqual(new[] { search }), "both columns share one search box");
        search.Text = ProcessName(originals[1]);
        FinishLayout(window);
        Check(ReferenceEquals(list.SelectedItem, originals[1]) &&
              Descendants<System.Windows.Controls.Primitives.UniformGrid>(list).Any(grid => grid.Columns == 2),
            "search keeps a matching selection and the two-column layout");

        var rows = (IList)list.ItemsSource;
        var vmType = originals[0].GetType();
        var appWindow = vmType.GetProperty("AppWindow").GetValue(originals[0]);
        for (int i = 0; i < 100; i++)
            rows.Add(Activator.CreateInstance(vmType, appWindow));
        FinishLayout(window);
        Check(Math.Abs(Tile(2).Y - Tile(0).Y - 42) < 1,
            "two-column rows stay 42 DIP when the list overflows");
        list.ScrollIntoView(rows[rows.Count - 1]);
        FinishLayout(window);
        Check(scroll.ScrollableHeight > 0 && Math.Abs(scroll.ScrollableHeight - scroll.VerticalOffset) < 1,
            "two-column overflow can scroll the last window into view");

        SetOption(false, "Ok");
        settings.Reload();
        FinishLayout(window);
        Check(!(bool)settings[setting] && Tile(0).X == Tile(1).X && Tile(0).Y < Tile(1).Y,
            "turning the option off restores and saves single-column mode");

        Point Tile(int index) => ((ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(index))
            .TranslatePoint(new Point(), list);

        void SetOption(bool enabled, string button)
        {
            var options = new Switcheroo.OptionsWindow();
            var toggle = (CheckBox)options.FindName("TwoColumnLayoutCheckBox");
            Check(toggle.IsChecked == (bool)settings[setting], "Options shows the saved layout");
            toggle.IsChecked = enabled;
            // This isolated fixture keeps the activation-method warning out of the save path.
            ((CheckBox)options.FindName("AltTabCheckBox")).IsChecked = true;
            ((Button)options.FindName(button)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }

    private static void CheckEmptyDesktopLayout(Window window, MethodInfo center, object monitor, object focus)
    {
        var type = window.GetType();
        var desktops = new[] { new Switcheroo.Core.VirtualDesktop(Guid.NewGuid(), "Fixture 1"),
                               new Switcheroo.Core.VirtualDesktop(Guid.NewGuid(), "Fixture 2") };
        type.GetMethod("RebuildDesktopColumns", Hidden).Invoke(window, new object[] { desktops });
        var columns = (Grid)window.FindName("ColumnsGrid");
        var lists = Descendants<ListBox>(columns).ToArray();
        var cache = (IDictionary)type.GetField("_searchDesktopIds", Hidden).GetValue(window);
        var sample = ((IEnumerable)type.GetField("_unfilteredWindowList", Hidden).GetValue(window)).Cast<object>().Take(2).ToArray();
        cache.Clear();
        cache[(IntPtr)Handle(sample[0])] = desktops[1].Id;
        ((IList)lists[1].ItemsSource).Add(sample[0]);
        ProbeProgram.Settings["TwoColumnLayout"] = true;
        Layout();
        Check(columns.ColumnDefinitions[0].ActualWidth == 0 &&
              Math.Abs(columns.ColumnDefinitions[1].ActualWidth - columns.ActualWidth) < 1,
            "an empty first desktop gives its width to the occupied desktop on the right");
        type.GetMethod("SetActiveColumn", Hidden).Invoke(window, new[] { (object)1, focus, false });
        Check((Guid)type.GetMethod("GetActiveDesktopId", Hidden).Invoke(window, null) == desktops[1].Id &&
              ReferenceEquals(lists[1].SelectedItem, sample[0]), "selection still targets the real desktop after hiding the first column");

        cache[(IntPtr)Handle(sample[1])] = desktops[0].Id;
        Layout();
        Check(Math.Abs(columns.ColumnDefinitions[0].ActualWidth - columns.ActualWidth / 2) < 1,
            "both occupied desktops get equal widths even if the current search shows no rows on one");
        type.GetMethod("RemoveWindowFromAllLists", Hidden).Invoke(window, new[] { sample[0] });
        Layout();
        Check(columns.ColumnDefinitions[1].ActualWidth == 0,
            "removing the last window on a desktop releases its width");

        cache.Clear();
        Layout();
        Check(Math.Abs(columns.ColumnDefinitions[0].ActualWidth - columns.ActualWidth) < 1,
            "the panel keeps one desktop when all desktops are empty");

        ProbeProgram.Settings["TwoColumnLayout"] = false;
        Layout();
        Check(Math.Abs(columns.ColumnDefinitions[0].ActualWidth - columns.ActualWidth / 2) < 1,
            "single-column mode still shows all desktops");

        void Layout()
        {
            center.Invoke(window, new[] { monitor });
            FinishLayout(window);
        }
    }

    private static void Toggle(Window window, MethodInfo toggle, object sample)
    {
        toggle.Invoke(window, new object[] { new MenuItem { DataContext = sample }, new RoutedEventArgs() });
        FinishLayout(window);
    }

    private static void CheckRejectedWindowEdits(Window window, ListBox list, object sample, string settingsPath)
    {
        var settings = ProbeProgram.Settings;
        var provider = settings.Properties["PinnedProcesses"].Provider;
        var path = (string)provider.GetType().GetField("_filePath", Hidden).GetValue(provider);
        if (!string.Equals(path, settingsPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Will not damage a non-probe settings file.");
        var original = File.ReadAllBytes(path);
        var pins = settings["PinnedProcesses"];
        var service = window.GetType().GetField("_highlightService", Hidden).GetValue(window);
        var rules = (IList)service.GetType().GetProperty("Rules").GetValue(service, null);
        var before = rules.Cast<object>().ToArray();
        var ruleType = Type.GetType("Switcheroo.Core.Highlighting.HighlightRule, Switcheroo.Core", true);
        var candidate = Activator.CreateInstance(ruleType);
        var pinsBefore = list.Items.Cast<object>().Where(IsPinned).ToArray();
        try
        {
            File.WriteAllText(path, "<settings><broken");
            Toggle(window, window.GetType().GetMethod("ContextMenu_PinUnpin", Hidden), sample);
            Check(ReferenceEquals(pins, settings["PinnedProcesses"])
                && list.Items.Cast<object>().Where(IsPinned).SequenceEqual(pinsBefore),
                "failed pin save leaves the displayed and in-memory pins unchanged");
            Check(!(bool)service.GetType().GetMethod("AddRule").Invoke(service, new[] { candidate })
                && rules.Cast<object>().SequenceEqual(before), "failed highlight save leaves existing rules unchanged");
            Check(File.ReadAllText(path) == "<settings><broken", "failed window edits preserve the damaged settings file");
        }
        finally
        {
            File.WriteAllBytes(path, original);
        }
    }

    private static void CheckOptionsLayout(Assembly assembly)
    {
        var type = assembly.GetType("Switcheroo.OptionsWindow", true);
        var options = (Window)Activator.CreateInstance(type);
        options.ShowActivated = false;
        options.Show();
        FinishLayout(options);
        var tabs = (TabControl)options.FindName("OptionsTabs");
        Check(tabs.Items.Count == 5 && Math.Abs(options.ActualHeight - Math.Min(640, options.MaxHeight)) < 2 &&
            Math.Abs(options.ActualWidth - Math.Min(540, options.MaxWidth)) < 2,
            $"portable Options opens with five tabs at {options.ActualWidth:0} × {options.ActualHeight:0} DIP within the work area");
        if (options.MaxHeight >= 640 && options.MaxWidth >= 540)
        {
            foreach (TabItem tab in tabs.Items)
            {
                tabs.SelectedItem = tab;
                FinishLayout(options);
                var scroll = (ScrollViewer)tabs.SelectedContent;
                if (scroll.ScrollableHeight > 1 || scroll.ExtentWidth > scroll.ViewportWidth + 1)
                    Console.WriteLine($"Overflow {tab.Header}: {scroll.ScrollableWidth} horizontal, {scroll.ScrollableHeight} vertical DIP");
                Check(scroll.ScrollableHeight <= 1 && scroll.ExtentWidth <= scroll.ViewportWidth + 1,
                    $"Options tab {tab.Header} fits at the default size");
            }
        }
        options.Height = 250;
        var ok = (Button)options.FindName("Ok");
        var cancel = (Button)options.FindName("Cancel");
        var fields = new[] { "HotKeyCheckBox", "AppShortcutRows", "TwoColumnLayoutCheckBox", "MaxResultsCheckBox", "ExportSettingsButton" };
        for (int i = 0; i < fields.Length; i++)
        {
            string name = fields[i];
            tabs.SelectedIndex = i;
            FinishLayout(options);
            var scroll = (ScrollViewer)tabs.SelectedContent;
            if (tabs.SelectedIndex == 0)
                Check(scroll.ScrollableHeight > 0, "only the tab body scrolls on a short Options window");
            scroll.ScrollToBottom();
            FinishLayout(options);
            double contentBottom = scroll.TranslatePoint(new Point(0, scroll.ActualHeight), options).Y;
            Check(((FrameworkElement)options.FindName(name)).IsVisible && ok.IsVisible && cancel.IsVisible &&
                  ok.TranslatePoint(new Point(), options).Y >= contentBottom,
                $"Options tab exposes {name} with OK and Cancel outside its scroll area");
        }
        foreach (string name in new[] { "ExportSettingsButton", "ImportSettingsButton", "RestoreSettingsButton" })
            Check(((Button)options.FindName(name)).IsVisible, "Backup tab exposes " + name);

        var width = (TextBox)options.FindName("MaxPanelWidthBox");
        type.GetMethod("FocusAppearanceField", Hidden).Invoke(options, new[] { width });
        FinishLayout(options);
        Check(ReferenceEquals(tabs.SelectedItem, options.FindName("AppearanceTab")) && width.IsVisible && width.SelectedText == width.Text,
            "invalid appearance settings can reveal and select the field from another tab");
        options.Close();
    }

    private static void CheckFormattedSearchText(Assembly assembly)
    {
        var attachedProperty = assembly.GetType("Switcheroo.FormattedTextAttribute", true).GetMethod("SetFormattedText");
        var text = new TextBlock();
        attachedProperty.Invoke(null, new object[] { text, " a &amp; <Bold>&lt;b&gt;</Bold> <Bold>c</Bold> " });
        var value = new System.Windows.Documents.TextRange(text.ContentStart, text.ContentEnd).Text;
        Check(value == " a & <b> c ", "search highlighting preserves escaped characters and spaces");
        Check(text.Inlines.OfType<System.Windows.Documents.Bold>()
            .Select(bold => new System.Windows.Documents.TextRange(bold.ContentStart, bold.ContentEnd).Text)
            .SequenceEqual(new[] { "<b>", "c" }), "search highlighting draws only the matched segments in bold");
        attachedProperty.Invoke(null, new object[] { text, "<Bold>x</Bold><Unexpected/>" });
        Check(new System.Windows.Documents.TextRange(text.ContentStart, text.ContentEnd).Text ==
            "<Bold>x</Bold><Unexpected/>", "unexpected markup renders as literal text");
    }

    private static void BenchmarkSearch(Window window, ListBox list, object desktop)
    {
        var samples = list.Items.Cast<object>().Where(w => ProcessName(w).Length > 2)
            .GroupBy(ProcessName, StringComparer.OrdinalIgnoreCase).Take(2).Select(g => g.First()).ToArray();
        if (samples.Length != 2)
            throw new InvalidOperationException("Benchmark needs two different applications");
        var type = window.GetType();
        var filter = type.GetMethod("FilterList", Hidden);
        var snapshot = (IList)type.GetField("_unfilteredWindowList", Hidden).GetValue(window);
        var displayOrder = (IList)desktop.GetType().GetProperty("DisplayOrder").GetValue(desktop, null);
        var appWindow = samples[0].GetType().GetProperty("AppWindow");
        var title = samples[0].GetType().GetProperty("FormattedTitle");
        var processTitle = samples[0].GetType().GetProperty("FormattedProcessTitle");
        foreach (int count in new[] { 13, 251 })
        {
            window.Hide();
            snapshot.Clear();
            displayOrder.Clear();
            for (int i = 0; i < count; i++)
            {
                var sample = samples[i % 2];
                var row = Activator.CreateInstance(sample.GetType(), appWindow.GetValue(sample, null));
                title.SetValue(row, title.GetValue(sample, null), null);
                processTitle.SetValue(row, processTitle.GetValue(sample, null), null);
                snapshot.Add(row);
                displayOrder.Add(row);
            }
            var open = new double[7];
            var searchTimes = new double[7];
            var stopwatch = new System.Diagnostics.Stopwatch();
            for (int i = -1; i < 7; i++)
            {
                window.Hide();
                var items = (IList)list.ItemsSource;
                items.Clear();
                foreach (var row in snapshot) items.Add(row);
                stopwatch.Restart();
                window.Show();
                window.Opacity = 1;
                FinishLayout(window);
                if (i >= 0) open[i] = stopwatch.Elapsed.TotalMilliseconds;

                stopwatch.Restart();
                filter.Invoke(window, new object[] { ProcessName(samples[0]) + "." });
                FinishLayout(window);
                if (i >= 0) searchTimes[i] = stopwatch.Elapsed.TotalMilliseconds;
                if (list.Items.Count != (count + 1) / 2)
                    throw new InvalidOperationException("Benchmark query did not produce the expected row count");
            }
            Array.Sort(open);
            Array.Sort(searchTimes);
            Console.WriteLine("BENCH rows={0} open_ms={1:F1} search_ms={2:F1}", count, open[3], searchTimes[3]);
        }
        window.Hide();
    }

    private static System.Collections.Generic.IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T) yield return (T)child;
            foreach (var element in Descendants<T>(child)) yield return element;
        }
    }

    private static void CheckHighlightButtons(Window window, ListBox list, object sample, string captureDirectory)
    {
        list.ScrollIntoView(sample);
        FinishLayout(window);
        var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(sample);
        var menu = row.ContextMenu;
        string[] tags = { "Red", "Orange", "Green", "Blue", "Purple", "Gold", "Cyan", "HotPink", "Teal", "Silver",
            "Flag", "Star", "Warn", "Fire", "Heart", "Rocket" };
        string[] markers = { "\U0001F6A9", "\u2B50", "\u26A0\uFE0F", "\U0001F525", "❤️", "🚀" };
        for (int i = 0; i < tags.Length; i++)
        {
            menu.PlacementTarget = row;
            menu.IsOpen = true;
            FinishLayout(window);
            var button = Descendants<Button>(menu).Single(b => Equals(Switcheroo.Highlighting.HighlightPalette.Find(b.Tag)?.Name, tags[i]));
            Check(button.IsVisible && button.ActualWidth > 0, "visible highlight button " + tags[i]);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            FinishLayout(window);
            if (i < 10)
            {
                var brush = (SolidColorBrush)sample.GetType().GetProperty("HighlightBackgroundBrush").GetValue(sample, null);
                var expected = (Color)ColorConverter.ConvertFromString(tags[i]);
                Check(brush != null && brush.Color == Color.FromArgb(64, expected.R, expected.G, expected.B), "row color " + tags[i]);
            }
            else
            {
                string expected = markers[i - 10];
                Check(Equals(sample.GetType().GetProperty("Marker").GetValue(sample, null), expected)
                    && Descendants<FrameworkElement>(row).Any(el => el.GetType().Assembly.GetName().Name == "Emoji.Wpf"
                        && el.GetType().GetProperty("Text") != null && Equals(el.GetType().GetProperty("Text").GetValue(el, null), expected)),
                    "row displays Unicode " + tags[i]);
            }
        }
        if (captureDirectory != null)
        {
            var theme = ProbeProgram.AppAssembly.GetType("Switcheroo.Theme", true).GetMethod("Apply");
            foreach (var appearance in new[] { "Light", "Dark" })
            {
                ProbeProgram.Settings["Theme"] = appearance;
                theme.Invoke(null, null);
                menu.PlacementTarget = row;
                menu.IsOpen = true;
                FinishLayout(window);
                var buttons = Descendants<Button>(menu)
                    .Where(b => Switcheroo.Highlighting.HighlightPalette.Find(b.Tag)?.Marker != null).ToArray();
                Check(buttons.Length == 20 && buttons.All(b => b.IsVisible && b.ActualWidth >= 24),
                    appearance + " quick menu displays all 20 emoji buttons");
                ProcessHighlightsProbe.SaveImage(menu, Path.Combine(captureDirectory, "quick-menu-" + appearance + ".png"));
                menu.IsOpen = false;
                FinishLayout(window);
            }
        }
    }
    private static void CheckIndependentHighlights(Window window, ListBox[] columns)
    {
        var rows = columns.SelectMany(list => list.Items.OfType<Switcheroo.AppWindowViewModel>()
            .Select(row => (List: list, Row: row))).ToArray();
        var brave = rows.FirstOrDefault(item => string.Equals(item.Row.ProcessTitle, "brave", StringComparison.OrdinalIgnoreCase));
        var chatGpt = rows.FirstOrDefault(item => string.Equals(item.Row.ProcessTitle, "chatgpt", StringComparison.OrdinalIgnoreCase));
        if (brave.Row == null || chatGpt.Row == null || brave.Row.AppWindow.ClassName != chatGpt.Row.AppWindow.ClassName)
        {
            Console.WriteLine("Skipped: live Brave/ChatGPT comparison requires both windows with the same class; legacy-rule fixture is in process-highlights.");
            return;
        }
        var chatMarker = chatGpt.Row.Marker;
        var chatColor = chatGpt.Row.HighlightBackgroundBrush;
        bool chatPinned = chatGpt.Row.IsPinned;
        brave.List.ScrollIntoView(brave.Row);
        FinishLayout(window);
        var row = (ListBoxItem)brave.List.ItemContainerGenerator.ContainerFromItem(brave.Row);
        var menu = row.ContextMenu;
        foreach (var (name, marker) in new[] { ("Check", "✅"), ("Bolt", "⚡"), ("Blue", (string)null) })
        {
            menu.PlacementTarget = row;
            menu.IsOpen = true;
            FinishLayout(window);
            var button = Descendants<Button>(menu).Single(b => Switcheroo.Highlighting.HighlightPalette.Find(b.Tag)?.Name == name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            FinishLayout(window);
            var color = ((SolidColorBrush)brave.Row.HighlightBackgroundBrush).Color;
            Check((marker != null ? brave.Row.Marker == marker : color == Color.FromArgb(64, 0, 0, 255))
                && chatGpt.Row.Marker == chatMarker
                && ((SolidColorBrush)chatGpt.Row.HighlightBackgroundBrush).Color == ((SolidColorBrush)chatColor).Color
                && chatGpt.Row.IsPinned == chatPinned,
                "Brave " + name + " changes only Brave; same-class ChatGPT remains unchanged");
        }
    }

    private static void ToggleThroughPopup(Window window, ListBox list, object item)
    {
        list.ScrollIntoView(item);
        FinishLayout(window);
        var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(item);
        if (row == null) throw new InvalidOperationException("Could not realize the context menu's window row");
        var menu = row.ContextMenu;
        menu.PlacementTarget = row;
        menu.IsOpen = true;
        FinishLayout(window);
        if (!menu.IsOpen) throw new InvalidOperationException("Context menu failed to open");
        var pin = menu.Items.OfType<MenuItem>().Single(m => Equals(m.Tag, "PinUnpin"));
        Check(ReferenceEquals(pin.DataContext, item), "real menu targets the current row");
        bool closed = false;
        bool changedBeforeClose = false;
        RoutedEventHandler onClosed = (sender, args) => closed = true;
        System.ComponentModel.PropertyChangedEventHandler onPinChanged = (sender, args) =>
        {
            if (args.PropertyName == "IsPinned" && !closed)
                changedBeforeClose = true;
        };
        var model = (System.ComponentModel.INotifyPropertyChanged)item;
        bool wasPinned = IsPinned(item);
        menu.Closed += onClosed;
        model.PropertyChanged += onPinChanged;
        try
        {
            typeof(MenuItem).GetMethod("OnClick", Hidden).Invoke(pin, null);
            WaitForMenuUpdate(window, () => closed && IsPinned(item) != wasPinned);
        }
        finally
        {
            menu.Closed -= onClosed;
            model.PropertyChanged -= onPinChanged;
        }
        Check(!menu.IsOpen, "real menu closes after click");
        Check(!changedBeforeClose, "Pin/Unpin waits for the popup to finish closing");
        var rows = list.Items.Cast<object>().Select(x => list.ItemContainerGenerator.ContainerFromItem(x))
            .OfType<ListBoxItem>().ToArray();
        Check(window.IsVisible && window.Opacity == 1 && rows.Any(HasRenderedLabel),
            "Pin/Unpin returns a painted list without reopening or scrolling the panel");
    }

    internal static void WaitForMenuUpdate(Window window, Func<bool> complete)
    {
        var frame = new DispatcherFrame();
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.ContextIdle, window.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(15)
        };
        timer.Tick += (sender, args) =>
        {
            if (complete() || deadline.Elapsed > TimeSpan.FromSeconds(3))
                frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        if (!complete())
            throw new InvalidOperationException("Popup or window action did not finish");
    }
    private static void Wheel(Window window, MethodInfo wheel, int delta)
    {
        var args = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
        {
            RoutedEvent = Mouse.PreviewMouseWheelEvent
        };
        wheel.Invoke(window, new object[] { window, args });
    }
    private static void CheckRenderedRows(Window window, ListBox list, string state)
    {
        var scroll = (ScrollViewer)window.GetType().GetMethod("GetScrollViewer", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { list });
        scroll.ScrollToTop();
        FinishLayout(window);
        double bottom = 0;
        int count = Math.Min(list.Items.Count, (int)scroll.ViewportHeight);
        for (int i = 0; i < count; i++)
        {
            var row = list.ItemContainerGenerator.ContainerFromIndex(i) as ListBoxItem;
            if (row == null || !ReferenceEquals(row.Content, list.Items[i]) || row.ActualHeight <= 0)
            {
                Check(false, state + " missing or incorrect rendered row " + i);
                return;
            }
            double top = row.TranslatePoint(new Point(), scroll).Y;
            if (Math.Abs(top - bottom) > 1.5)
            {
                Check(false, state + " row " + i + " gap=" + (top - bottom));
                return;
            }
            if (!HasRenderedLabel(row))
            {
                Check(false, state + " no text at row " + i);
                return;
            }
            bottom = top + row.ActualHeight;
        }
        Check(count >= 3, state + " contiguous labeled rows (" + count + ")");
    }

    private static void CheckScrolledPin(Window window, ListBox list, object desktop, object sample)
    {
        var type = window.GetType();
        var getScroll = type.GetMethod("GetScrollViewer", BindingFlags.Static | BindingFlags.NonPublic);
        var scroll = (ScrollViewer)getScroll.Invoke(null, new object[] { list });
        var original = list.Items.Cast<object>().ToArray();
        var other = original.First(w => !StringComparer.OrdinalIgnoreCase.Equals(ProcessName(w), ProcessName(sample)));
        var vmType = sample.GetType();
        var property = vmType.GetProperty("AppWindow");
        var snapshot = (IList)type.GetField("_unfilteredWindowList", Hidden).GetValue(window);
        var displayOrder = (IList)desktop.GetType().GetProperty("DisplayOrder").GetValue(desktop, null);
        var items = (IList)list.ItemsSource;
        items.Clear();
        displayOrder.Clear();
        snapshot.Clear();
        for (int i = 0; i < 100; i++)
        {
            var fixture = i % 4 == 3 ? sample : other;
            var item = Activator.CreateInstance(vmType, property.GetValue(fixture, null));
            vmType.GetProperty("FormattedTitle").SetValue(item, "Window " + (i + 1), null);
            vmType.GetProperty("FormattedProcessTitle").SetValue(item, ProcessName(item), null);
            items.Add(item);
            displayOrder.Add(item);
            snapshot.Add(item);
        }
        var target = items[79];
        var selected = items[76];
        var secondSelection = items[77];
        list.SelectedItem = selected;
        list.SelectedItems.Add(secondSelection);
        list.ScrollIntoView(target);
        FinishLayout(window);
        Check(scroll.VerticalOffset > 0, "long-list fixture is scrolled");
        CheckViewportRows(list, scroll, "before scrolled Pin");
        var before = items.Cast<object>().ToArray();
        ToggleThroughPopup(window, list, target);
        Check(list.SelectedItems.Contains(selected) && list.SelectedItems.Contains(secondSelection) &&
            list.SelectedItems.Count == 2, "scrolled Pin preserves both selected windows");
        var expected = before.Where((item, index) => index % 4 == 3)
            .Concat(before.Where((item, index) => index % 4 != 3));
        Check(list.Items.Cast<object>().SequenceEqual(expected), "scrolled Pin groups all matching rows while preserving their relative order");
        CheckViewportRows(list, scroll, "after scrolled Pin");
        ToggleThroughPopup(window, list, target);
        CheckViewportRows(list, scroll, "after scrolled Unpin");
        Check(list.Items.Cast<object>().SequenceEqual(displayOrder.Cast<object>()), "scrolled Unpin restores original row order");
        CheckRenderedRows(window, list, "after returning to top");
    }

    private static void CheckViewportRows(ListBox list, ScrollViewer scroll, string state)
    {
        var rows = Enumerable.Range(0, list.Items.Count).Select(index => new
        {
            Index = index,
            Row = list.ItemContainerGenerator.ContainerFromIndex(index) as ListBoxItem
        }).Where(item => item.Row != null).Select(item => new
        {
            item.Index,
            item.Row,
            Top = item.Row.TranslatePoint(new Point(), scroll).Y
        }).Where(item => item.Top + item.Row.ActualHeight > 1 && item.Top < scroll.ActualHeight - 1)
            .OrderBy(item => item.Top).ToArray();
        bool contiguous = rows.Length > 2 && rows.Select((item, i) =>
            ReferenceEquals(item.Row.Content, list.Items[item.Index]) && HasRenderedLabel(item.Row) &&
            (i == 0 || (item.Index == rows[i - 1].Index + 1 &&
                Math.Abs(item.Top - rows[i - 1].Top - rows[i - 1].Row.ActualHeight) <= 1.5))).All(x => x);
        Check(contiguous, state + " contiguous visual rows; offset=" + scroll.VerticalOffset +
            "; indices=" + string.Join(",", rows.Select(item => item.Index)));
    }

    private static bool HasRenderedLabel(DependencyObject visual)
    {
        var text = visual as TextBlock;
        if (text != null && text.IsVisible && text.Inlines.Count > 0 &&
                !string.IsNullOrWhiteSpace(new System.Windows.Documents.TextRange(text.ContentStart, text.ContentEnd).Text))
            return true;
        return Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(visual))
            .Any(i => HasRenderedLabel(VisualTreeHelper.GetChild(visual, i)));
    }
    private static void Drain(Window window)
    {
        var frame = new DispatcherFrame();
        window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
    private static void FinishLayout(Window window) { window.UpdateLayout(); Drain(window); window.UpdateLayout(); }
    private static void CheckHeight(Window window, Border border, double expected, string state)
    {
        var source = PresentationSource.FromVisual(window);
        double actual = border.ActualHeight * source.CompositionTarget.TransformToDevice.M22;
        Check(Math.Abs(expected - actual) < 2, "height " + state + " actual=" + actual + " expected=" + expected);
    }
    private static string ProcessName(object item) { return (string)item.GetType().GetProperty("ProcessTitle").GetValue(item, null); }
    private static long Handle(object item) { return ((IntPtr)item.GetType().GetProperty("HWnd").GetValue(item, null)).ToInt64(); }
    private static bool IsPinned(object item) { return (bool)item.GetType().GetProperty("IsPinned").GetValue(item, null); }
    private static void Check(bool pass, string message)
    {
        Console.WriteLine((pass ? "PASS: " : "FAIL: ") + message);
        if (!pass) failures++;
    }
}
