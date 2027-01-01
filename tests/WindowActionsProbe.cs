using System;
using System.Collections;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Switcheroo;
using Switcheroo.Core;
using Keys = System.Windows.Forms.Keys;

internal static class WindowActionsProbe
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static int Run()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Theme.Apply();
            var first = Fixture("Switcheroo probe project Zephyr");
            var second = Fixture("Switcheroo probe project Nimbus");
            var a = new WindowInteropHelper(first).Handle;
            var b = new WindowInteropHelper(second).Handle;
            var panel = new MainWindow { ShowActivated = false };
            app.MainWindow = panel;
            var settings = ProbeProgram.Settings;
            var type = typeof(MainWindow);
            var key = Process.GetCurrentProcess().ProcessName;
            var search = (TextBox)panel.FindName("tb");
            var initialSlots = new StringCollection();
            initialSlots.AddRange(Enumerable.Range(0, 10).Select(i => i == 8 ? "ReservedProbeApp" : "").ToArray());
            settings["AppShortcutProcesses"] = initialSlots;
            ProbeProgram.ShowPanel(panel, activate: false);
            Require(!(bool)settings["GroupAppWindows"] && FixtureRows().Count() == 2, "flat window rows remain the default");

            var row = FixtureRows().Single(item => item.HWnd == a);
            var fixtureList = Columns().Single(list => list.Items.Contains(row));
            fixtureList.ScrollIntoView(row);
            panel.UpdateLayout();
            var container = (ListBoxItem)fixtureList.ItemContainerGenerator.ContainerFromItem(row);
            var menu = container?.ContextMenu ?? throw new InvalidOperationException("The real window row did not expose a context menu.");
            var shortcuts = menu.Items.OfType<MenuItem>().Single(item => item.Tag is string tag && tag.Contains("Shortcut"));
            Require(Equals(shortcuts.Tag, "AppShortcuts"), "the row offers only app shortcut assignment");
            Populate(row);
            var slots = shortcuts.Items.OfType<MenuItem>().ToArray();
            Require(slots.Length == 37 && Equals(slots[0].Header, "Alt+1 — Available") &&
                Equals(slots[7].Header, "Alt+8 — ReservedProbeApp") && Equals(slots[9].Header, "Alt+0 — Available") &&
                Equals(slots[10].Header, "Alt+A — Available") && Equals(slots[35].Header, "Alt+Z — Available"),
                "row menu shows digit and letter slots, including occupants and free slots");
            Click(slots[0]);
            Require(FixtureRows().All(item => item.ShortcutLabel == "Alt+1"), "assigning from a row updates every window of the app");
            Populate(row);
            Require(((MenuItem)shortcuts.Items[0]).IsChecked && !((MenuItem)shortcuts.Items[0]).IsEnabled, "the bound slot is identified");
            Click((MenuItem)shortcuts.Items[35]);
            Require(FixtureRows().All(item => item.ShortcutLabel == "Alt+Z"), "moving to a letter updates every window of the app");
            settings.Reload();
            var saved = (StringCollection)settings["AppShortcutProcesses"];
            Require(saved[1] == "" && string.Equals(saved[35], key, StringComparison.OrdinalIgnoreCase) && saved[8] == "ReservedProbeApp",
                "moving the shortcut persists and preserves other occupants");
            Populate(row);
            Click(shortcuts.Items.OfType<MenuItem>().Last());
            Require(FixtureRows().All(item => item.ShortcutLabel == null), "clear refreshes all same-app labels");
            settings.Reload();
            Require(((StringCollection)settings["AppShortcutProcesses"])[35] == "", "clear persists");
            var setShortcut = type.GetMethod("SetAppShortcut", Hidden);
            bool asked = false;
            Func<string, int, string, bool> deny = (candidate, digit, occupant) =>
            {
                asked = AppShortcutsMatch(candidate, key) && digit == 8 && occupant == "ReservedProbeApp";
                return false;
            };
            setShortcut.Invoke(panel, new object[] { key, 8, deny });
            Require(asked && ((StringCollection)settings["AppShortcutProcesses"])[8] == "ReservedProbeApp",
                "rejecting confirmation preserves the occupied slot");
            Func<string, int, string, bool> allow = (_, _, _) => true;
            setShortcut.Invoke(panel, new object[] { key, 8, allow });
            settings.Reload();
            Require(AppShortcutsMatch(((StringCollection)settings["AppShortcutProcesses"])[8], key) &&
                FixtureRows().All(item => item.ShortcutLabel == "Alt+8"), "confirming replaces the occupied slot and persists");
            Populate(row);
            Click(shortcuts.Items.OfType<MenuItem>().Last());
            Console.WriteLine("PASS: row slot menu, assign, reassign, collision confirmation and cancellation, clear and portable persistence");

            // Set just the group option through the real Options panel and verify it survives reloading.
            var options = new OptionsWindow { ShowActivated = false };
            ((CheckBox)options.FindName("AltTabCheckBox")).IsChecked = true; // Avoid the no-activation-method warning; keep the global hotkey disabled.
            ((CheckBox)options.FindName("GroupAppWindowsCheckBox")).IsChecked = true;
            ((Button)options.FindName("Ok")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            options.Close();
            settings.Reload();
            settings["AltTabHook"] = false;
            Require((bool)settings["GroupAppWindows"], "group option persists");
            settings["TwoColumnLayout"] = true;
            // Deliberately make Nimbus more recent, without changing real desktop focus.
            type.GetMethod("RememberForeground", Hidden).Invoke(panel, new object[] { b });
            ProbeProgram.ShowPanel(panel, activate: false);
            row = FixtureRows().Single();
            Require(row.HWnd == b && row.AppGroupLabel == "▸ 2", "collapsed group uses the most recent member");
            ToggleGroup(row);
            Require(FixtureRows().Select(item => item.HWnd).SequenceEqual(new[] { b, a }) && row.AppGroupLabel == "▾ 2",
                "expanding reveals group members in recency order");
            ToggleGroup(row);
            Require(FixtureRows().Count() == 1, "collapse restores one representative");
            search.Text = "  ";
            Require(FixtureRows().Single().AppGroupLabel == "▸ 2", "blank input leaves the group collapsed");

            search.Text = $"app:{key} Zephyr";
            Require(FixtureRows().Select(item => item.HWnd).SequenceEqual(new[] { a }), "app and title filters reveal a collapsed member");
            search.Text = $"APP:\"{key}\" desktop:1";
            var columns = Columns().ToArray();
            int fixtureColumn = Array.FindIndex(columns, list => list.Items.OfType<AppWindowViewModel>().Any(item => item.HWnd == a));
            if (fixtureColumn != 0)
            {
                search.Text = $"APP:\"{key}\"";
                fixtureColumn = Array.FindIndex(columns, list => list.Items.OfType<AppWindowViewModel>().Any(item => item.HWnd == a));
                search.Text += $" desktop:{fixtureColumn + 1}";
            }
            Require(FixtureRows().Count() == 2 && FixtureRows().All(item => item.AppGroupLabel == null), "quoted app and desktop number filters show individual rows");
            var desktop = new VirtualDesktopManager().GetDesktops()[fixtureColumn];
            if (!desktop.Name.Contains('"'))
            {
                search.Text = $"app:{key} desktop:\"{desktop.Name}\"";
                Require(FixtureRows().Count() == 2, "quoted desktop name matches the same desktop");
            }
            search.Text = "desktop:99999";
            Require(!Rows().Any(), "a missing desktop number yields no results");
            search.Text = $"app:{key} is:pinned";
            Require(!FixtureRows().Any(), "pinned filter initially excludes unpinned app");
            type.GetMethod("ToggleApplicationPin", Hidden).Invoke(panel, new object[] { row });
            Require(FixtureRows().Count() == 2 && FixtureRows().All(item => item.IsPinned), "pinning updates the active structured search");
            type.GetMethod("ToggleApplicationPin", Hidden).Invoke(panel, new object[] { row });
            Require(!FixtureRows().Any(), "unpinning removes both windows from the pinned filter");
            search.Clear();
            Require(FixtureRows().Count() == 1, "clearing search restores the collapsed group");
            Console.WriteLine("PASS: group option persists; recency, expand/collapse, shared structured search and filter updates");

            // A hidden shortcut member is still reachable: selecting the same digit twice expands the group.
            row = FixtureRows().Single();
            Populate(row);
            Click((MenuItem)shortcuts.Items[0]);
            var selectDigit = type.GetMethod("SelectAppShortcut", Hidden);
            var selection = type.GetMethod("GetSelectedWindowHandle", Hidden);
            selectDigit.Invoke(panel, new object[] { 1 });
            Require((IntPtr)selection.Invoke(panel, null) == b, "first digit selects the recent member");
            selectDigit.Invoke(panel, new object[] { 1 });
            Require((IntPtr)selection.Invoke(panel, null) == a && FixtureRows().Count() == 2, "repeat digit reveals and selects a hidden group member");
            Console.WriteLine("PASS: numbered shortcuts retain access to every window in a collapsed app group");

            var groupList = Columns().Single(list => list.Items.Contains(row));
            groupList.ScrollIntoView(row);
            panel.UpdateLayout();
            var groupedContainer = (ListBoxItem)groupList.ItemContainerGenerator.ContainerFromItem(row);
            type.GetMethod("PopulateWindowActions", Hidden).Invoke(panel, new object[] { groupedContainer.ContextMenu, row });
            VerifyShortcutMenuTheme(groupedContainer);
            var handle = new WindowInteropHelper(panel).Handle;
            AppShortcutProbe.ActivateFixture(panel, handle);
            search.Focus();
            void GroupKey()
            {
                Require(ManagedWinapi.Windows.SystemWindow.ForegroundWindow.HWnd == handle &&
                    search.IsKeyboardFocused && Keyboard.Modifiers == ModifierKeys.None,
                    "Ctrl+G targets only the owned panel");
                var ctrl = new ManagedWinapi.KeyboardKey(Keys.LControlKey);
                var g = new ManagedWinapi.KeyboardKey(Keys.G);
                ctrl.Press();
                try { g.Press(); g.Release(); }
                finally { ctrl.Release(); }
                panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            }
            groupList.SelectedItem = FixtureRows().Single(item => item.HWnd == a);
            GroupKey();
            Require(FixtureRows().Single().HWnd == b && (IntPtr)selection.Invoke(panel, null) == b,
                "Ctrl+G on a member collapses to the group's representative");
            GroupKey();
            Require(FixtureRows().Select(item => item.HWnd).SequenceEqual(new[] { b, a }),
                "Ctrl+G on a representative expands in recency order");
            var third = Fixture("Switcheroo probe project Zenith");
            var c = new WindowInteropHelper(third).Handle;
            search.Text = $"app:{key}";
            GroupKey();
            Require(search.Text == $"app:{key}" && FixtureRows().Length == 2, "Ctrl+G leaves search results flat");
            search.Clear();
            var pinned = FixtureRows().Single(item => item.HWnd == b);
            type.GetMethod("SetWindowPreference", Hidden).Invoke(panel, [pinned, true, null]);
            var other = Rows().Single(item => (item.HWnd == a || item.HWnd == c) && item.AppGroupLabel != null);
            var label = other.AppGroupLabel;
            GroupKey();
            Require(other.AppGroupLabel == label && (IntPtr)selection.Invoke(panel, null) == b && pinned.IsPinned,
                "Ctrl+G on a separately pinned window leaves the other group untouched");
            Console.WriteLine("PASS: Ctrl+G collapse, expand, search and standalone pin");
            const string query = "Switcheroo probe project";
            search.Text = query;
            void RunFromMenu(IntPtr target, Action beforeClick, Func<bool> complete, string resource = "Ui.SwitchToWindow")
            {
                var item = Rows().Single(r => r.HWnd == target);
                type.GetMethod("SelectSearchResult", Hidden).Invoke(panel, [item]);
                panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Require((bool)type.GetMethod("OpenSelectedWindowActions", Hidden).Invoke(panel, null),
                    "the selected fixture opens its row menu");
                var context = (ContextMenu)type.GetField("_rowContextMenu", Hidden).GetValue(panel);
                var command = context.Items.OfType<MenuItem>().Single(entry => Equals(entry.Header, panel.FindResource(resource)));
                Require(context.IsOpen && command.DataContext == item, "action targets only the owned fixture");
                panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Require(context.IsOpen && command.DataContext == item, $"{resource} still targets the fixture after layout");
                beforeClick();
                Require(context.IsOpen && command.DataContext == item,
                    $"{resource} at click: open={context.IsOpen}, same row={command.DataContext == item}");
                typeof(MenuItem).GetMethod("OnClick", Hidden).Invoke(command, null);
                PanelBehaviorProbe.WaitForMenuUpdate(panel, () => !context.IsOpen && complete());
            }
            RunFromMenu(c, third.Close, () => Rows().All(item => item.HWnd != c) || !panel.IsVisible);
            Require(panel.IsVisible && panel.Opacity == 1 && search.Text == query && search.IsKeyboardFocused &&
                Rows().All(item => item.HWnd != c) && FixtureRows().Length == 2,
                $"stale menu recovery: visible={panel.IsVisible}, opacity={panel.Opacity}, query={search.Text == query}, " +
                $"focus={search.IsKeyboardFocused}, stale={Rows().Any(item => item.HWnd == c)}, other={FixtureRows().Length}");
            foreach (string action in new[] { "Ui.CopyWindowTitle", "Ui.OpenFileLocation", "Ui.ConfigureHighlights", "Alt+N" })
            {
                var temporary = Fixture(query + " transient");
                var target = new WindowInteropHelper(temporary).Handle;
                ProbeProgram.LoadPanel(panel);
                if (action == "Alt+N")
                {
                    var selected = Rows().Single(item => item.HWnd == target);
                    type.GetMethod("SelectSearchResult", Hidden).Invoke(panel, [selected]);
                    temporary.Close();
                    Require((IntPtr)selection.Invoke(panel, null) == target, "Alt+N targets only the closed fixture");
                    MainWindow.StartNewInstanceCommand.Execute(null, panel);
                }
                else
                    RunFromMenu(target, temporary.Close, () => Rows().All(item => item.HWnd != target), action);
                Require(panel.IsVisible && search.IsKeyboardFocused && search.Text == query &&
                    Rows().All(item => item.HWnd != target) && FixtureRows().Length == 2,
                    $"{action} removes a closed target and keeps the search ready");
            }
            Console.WriteLine("PASS: copy title, open location, highlight configuration and Alt+N recover from closed targets");
            string process = Rows().Single(row => row.HWnd == a).ProcessTitle;
            Window Editor() => (Window)type.GetField("_highlightConfigWindow", Hidden).GetValue(panel);
            RunFromMenu(a, () => { }, () => Editor()?.IsVisible == true, "Ui.ConfigureHighlights");
            Require(!panel.IsVisible && !string.IsNullOrWhiteSpace(process) &&
                ((TextBox)Editor().FindName("TxtPattern")).Text == process, "the highlight editor targets the live fixture");
            Editor().Close();
            ProbeProgram.ShowPanel(panel);
            search.Text = query;
            RunFromMenu(a, () => { }, () => !panel.IsVisible && ManagedWinapi.Windows.SystemWindow.ForegroundWindow.HWnd == a);
            Require(!panel.IsVisible && ManagedWinapi.Windows.SystemWindow.ForegroundWindow.HWnd == a,
                "a live row menu activates the requested fixture and dismisses the panel");
            Console.WriteLine("PASS: row menu recovers from a closed target and still switches to a live fixture");
            return 0;

            void Populate(AppWindowViewModel window) => type.GetMethod("PopulateWindowActions", Hidden).Invoke(panel, new object[] { menu, window });
            void ToggleGroup(AppWindowViewModel window)
            {
                var list = Columns().Single(column => column.Items.Contains(window));
                list.ScrollIntoView(window);
                panel.UpdateLayout();
                var toggle = DescendantNamed<Button>((DependencyObject)list.ItemContainerGenerator.ContainerFromItem(window), "AppGroupToggle");
                Require(toggle != null && toggle.IsVisible && Equals(toggle.Content, window.AppGroupLabel), "the real group button renders on the representative row");
                Require(toggle.ToolTip?.ToString().Contains("Ctrl+G") == true &&
                    System.Windows.Automation.AutomationProperties.GetAcceleratorKey(toggle) == "Ctrl+G",
                    "the group button exposes the keyboard shortcut visually and to accessibility tools");
                var isToggle = type.GetMethod("IsAppGroupToggle", BindingFlags.Static | BindingFlags.NonPublic);
                Require((bool)isToggle.Invoke(null, new object[] { toggle }), "row click handling recognizes the group button");
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            AppWindowViewModel[] Rows() => Columns().SelectMany(list => list.Items.OfType<AppWindowViewModel>()).ToArray();
            AppWindowViewModel[] FixtureRows() => Rows().Where(item => item.HWnd == a || item.HWnd == b).ToArray();
            ListBox[] Columns() => ((IList)type.GetField("_listBoxes", Hidden).GetValue(panel)).Cast<ListBox>().ToArray();
        }
        finally
        {
            app.Shutdown();
        }
    }

    private static void VerifyShortcutMenuTheme(ListBoxItem container)
    {
        var settings = ProbeProgram.Settings;
        var previousTheme = settings["Theme"];
        var menu = container.ContextMenu;
        var shortcuts = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "AppShortcuts"));
        menu.PlacementTarget = container;
        menu.IsOpen = true;
        try
        {
            shortcuts.IsSubmenuOpen = true;
            foreach (var theme in new[] { "Dark", "Light", "System" })
            {
                settings["Theme"] = theme;
                Theme.Apply();
                menu.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var group = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "ToggleAppGroup"));
                var hint = DescendantNamed<TextBlock>(group, "GestureHint");
                Require(hint?.IsVisible == true && hint.Text == "Ctrl+G" && hint.ActualWidth > 0,
                    $"{theme}: group shortcut is visible in the menu");
                var popup = (Popup)shortcuts.Template.FindName("PART_Popup", shortcuts);
                Require(popup?.IsOpen == true, $"{theme}: the real shortcut popup is open");
                var surface = FindSurface(popup.Child);
                Require(SameColor(surface?.Background, "ControlBackgroundBrush") &&
                    SameColor(surface.BorderBrush, "WindowBorderBrush"), $"{theme}: popup background and border match the app theme");
                var slots = shortcuts.Items.OfType<MenuItem>().ToArray();
                Require(slots.All(item => item.IsVisible && SameColor(item.Foreground, "PrimaryTextBrush")),
                    $"{theme}: shortcut and clear labels are visible and use the theme foreground");
                Require(slots[0].IsChecked && !slots[0].IsEnabled, $"{theme}: the assigned slot is checked and disabled");
                Require(DescendantNamed<Path>(slots[0], "CheckedGlyph")?.IsVisible == true &&
                    DescendantNamed<Path>(slots[1], "CheckedGlyph")?.IsVisible == false,
                    $"{theme}: only the bound slot renders a checkmark");
                Require(SameColor(shortcuts.Items.OfType<Separator>().Single().Background, "WindowBorderBrush"),
                    $"{theme}: separator uses the theme border");
                Require(slots[1].Focus(), $"{theme}: an enabled slot accepts keyboard focus");
                slots[1].RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(slots[1]), 0, Key.Down)
                {
                    RoutedEvent = Keyboard.KeyDownEvent
                });
                menu.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Require(slots[2].IsKeyboardFocused && SameColor(DescendantNamed<Border>(slots[2], "HeaderSurface")?.Background,
                    "ControlMouseOverBrush"), $"{theme}: Down navigates to the next slot and highlights it with the theme brush");
                Console.WriteLine($"PASS: {theme} shortcut submenu renders themed colors and the bound marker; Down moves the highlight");
            }
        }
        finally
        {
            shortcuts.IsSubmenuOpen = false;
            menu.IsOpen = false;
            settings["Theme"] = previousTheme;
            Theme.Apply();
        }

        static bool SameColor(Brush brush, string resource) => brush is SolidColorBrush actual &&
            actual.Color == ((SolidColorBrush)Application.Current.FindResource(resource)).Color;

        static Border FindSurface(DependencyObject element)
        {
            if (element is Border { Background: SolidColorBrush } border) return border;
            if (element == null) return null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
                if (FindSurface(VisualTreeHelper.GetChild(element, i)) is { } child) return child;
            return null;
        }
    }

    private static Window Fixture(string title)
    {
        var window = new Window { Title = title, Width = 300, Height = 120, ShowActivated = false };
        window.Show();
        return window;
    }

    private static T DescendantNamed<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        if (root is T element && element.Name == name) return element;
        if (root == null) return null;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (DescendantNamed<T>(VisualTreeHelper.GetChild(root, i), name) is { } found)
                return found;
        return null;
    }

    private static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    private static bool AppShortcutsMatch(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static void Require(bool passed, string detail)
    {
        if (!passed) throw new InvalidOperationException("FAIL: " + detail);
    }
}
