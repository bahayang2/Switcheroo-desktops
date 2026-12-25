using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Switcheroo;

internal static class QuickToggleProbe
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string AutoSetting = "AutoSwitch";
    private const string GroupSetting = "GroupAppWindows";
    private const string Query = "QuickToggleProbeNimbus";

    internal static int Run()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Theme.Apply();
            var settings = ProbeProgram.Settings;
            settings[AutoSetting] = false;
            settings[GroupSetting] = false;
            settings["TwoColumnLayout"] = false;
            settings["MaximumResultCountEnabled"] = false;
            settings.Save();

            var a = ShowFixture("QuickToggleProbeZephyr");
            var b = ShowFixture(Query);
            var panel = new MainWindow { ShowActivated = false };
            app.MainWindow = panel;
            ProbeProgram.ShowPanel(panel, activate: false);
            Drain(panel);
            var auto = Named<ToggleButton>(panel, "QuickAutoSwitch");
            var group = Named<ToggleButton>(panel, "QuickGroupWindows");
            var privacy = Named<ToggleButton>(panel, "QuickPrivacy");
            var search = Named<TextBox>(panel, "tb");
            var columns = Named<Grid>(panel, "ColumnsGrid");
            Require(!auto.IsEnabled && group.IsEnabled, "only AutoSwitch is unavailable without the Alt+Tab hook");
            var automation = (IToggleProvider)new ToggleButtonAutomationPeer(auto).GetPattern(PatternInterface.Toggle);
            try
            {
                automation.Toggle();
                throw new InvalidOperationException("FAIL: disabled AutoSwitch accepted a WPF automation toggle");
            }
            catch (System.Windows.Automation.ElementNotEnabledException) { }
            VerifySaved(false, false);
            settings["AltTabHook"] = true;
            settings.Save();
            Drain(panel);
            Require(auto.IsEnabled && auto.IsChecked == false && group.IsChecked == false,
                "the header shows the saved unchecked values once the hook is enabled");

            var type = typeof(MainWindow);
            type.GetMethod("RememberForeground", Hidden).Invoke(panel, new object[] { a });
            var list = Lists().Single(column => column.Items.OfType<AppWindowViewModel>().Any(row => row.HWnd == a));
            list.SelectedItem = FixtureRows().Single(row => row.HWnd == b);
            RequireFlat("before grouping");
            Click(privacy);
            Drain(panel);
            Require(privacy.IsChecked == true && TitleFormatter.Anonymize &&
                FixtureRows().All(row => row.FormattedTitle == TitleFormatter.GetFakeTitle(row.HWnd.ToInt32())),
                "the header hides both window titles");
            Click(privacy);
            Drain(panel);
            Require(privacy.IsChecked == false && !TitleFormatter.Anonymize && FixtureRows().Any(row => row.FormattedTitle == Query),
                "the header restores the original titles");
            var privacyProvider = (IToggleProvider)new ToggleButtonAutomationPeer(privacy).GetPattern(PatternInterface.Toggle);
            privacyProvider.Toggle();
            Drain(panel);
            Require(privacy.IsChecked == true && TitleFormatter.Anonymize, "automation masks titles, not just the button");
            privacyProvider.Toggle();
            Drain(panel);
            Require(privacy.IsChecked == false && !TitleFormatter.Anonymize, "automation restores titles");
            Click(group);
            Drain(panel);
            Require(group.IsChecked == true, "the grouping button displays the newly saved state");
            var representative = FixtureRows().Single();
            Require(representative.HWnd == a, "grouping retains the recent representative instead of the hidden member");
            list.ScrollIntoView(representative);
            panel.UpdateLayout();
            var container = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(representative);
            Require(container != null && Visuals<Button>(container).Any(button => button.Name == "AppGroupToggle" && button.IsVisible),
                "the collapsed group renders an expand button");
            RequireOpenSelection(a, "");

            Click(group);
            Drain(panel);
            RequireFlat("after ungrouping");
            RequireOpenSelection(a, "");

            var groupProvider = (IToggleProvider)new ToggleButtonAutomationPeer(group).GetPattern(PatternInterface.Toggle);
            automation.Toggle();
            groupProvider.Toggle();
            Drain(panel);
            Require(auto.IsChecked == true && group.IsChecked == true && FixtureRows().Length == 1,
                "automation applies grouping to the open panel");
            VerifySaved(true, true);
            groupProvider.Toggle();
            automation.Toggle();
            Drain(panel);
            RequireFlat("after ungrouping via automation");
            VerifySaved(false, false);
            Console.WriteLine("PASS: automation applies and persists both quick settings in both directions");

            // Existing search presents individual matching windows, even when grouping is on.
            search.Text = Query;
            Drain(panel);
            Require(FixtureRows().Single().HWnd == b, "the title search isolates Nimbus");
            Click(group);
            Drain(panel);
            RequireOpenSelection(b, Query);
            Require(FixtureRows().Single().HWnd == b, "grouping during search preserves the matching individual row");
            VerifySaved(false, true);

            Click(auto);
            Drain(panel);
            Require(auto.IsChecked == true, "the automatic switch button displays the newly saved state");
            RequireOpenSelection(b, Query);
            VerifySaved(true, true);
            Console.WriteLine("PASS: quick toggles persist, regroup the rendered rows, and retain the open panel, query and selection");

            VerifyOptions(cancel: true);
            VerifyOptions(cancel: false);
            Console.WriteLine("PASS: quick toggles and Options share the saved values; Cancel discards the drafts");

            VerifyHeaderLayout(panel, auto, group);
            VerifyHeldAltRelease(auto, group);
            return 0;

            ListBox[] Lists() => Visuals<ListBox>(columns).Where(column => column.IsVisible).ToArray();

            AppWindowViewModel[] FixtureRows() => Lists().SelectMany(column => column.Items.OfType<AppWindowViewModel>())
                .Where(row => row.HWnd == a || row.HWnd == b).ToArray();

            void RequireFlat(string stage)
            {
                var rows = FixtureRows();
                Require(rows.Select(row => row.HWnd).ToHashSet().SetEquals(new[] { a, b }) &&
                    rows.All(row => row.AppGroupLabel == null), $"{stage}: both ungrouped fixture rows are visible");
            }

            void RequireOpenSelection(IntPtr handle, string query) =>
                Require(panel.IsVisible && panel.Opacity > 0 && search.Text == query &&
                    Lists().SelectMany(column => column.SelectedItems.OfType<AppWindowViewModel>())
                        .Select(row => row.HWnd).SequenceEqual(new[] { handle }),
                    $"the panel stays open with the same query and selected window ({(query.Length == 0 ? "unfiltered" : "filtered")})");

            void VerifySaved(bool expectAuto, bool expectGroup)
            {
                settings.Reload();
                Require(Equals(settings[AutoSetting], expectAuto) && Equals(settings[GroupSetting], expectGroup),
                    $"portable reload restores AutoSwitch={expectAuto} and GroupAppWindows={expectGroup}");
            }

            void VerifyOptions(bool cancel)
            {
                var options = new OptionsWindow { ShowActivated = false };
                var optionAuto = Named<CheckBox>(options, "AutoSwitch");
                var optionGroup = Named<CheckBox>(options, "GroupAppWindowsCheckBox");
                Require(optionAuto.IsChecked == true && optionGroup.IsChecked == true,
                    "Options opens with the values saved by the quick toggles");
                options.Show();
                Click(optionAuto);
                Click(optionGroup);
                Require(optionAuto.IsChecked == false && optionGroup.IsChecked == false &&
                    auto.IsChecked == true && group.IsChecked == true,
                    "draft Options changes do not change the live header");
                Click(Named<Button>(options, cancel ? "Cancel" : "Ok"));
                Drain(panel);
                Require(!options.IsVisible, $"{(cancel ? "Cancel" : "OK")} closes Options");
                Require(auto.IsChecked == cancel && group.IsChecked == cancel,
                    "the next view of the same header reflects Options OK, but ignores canceled changes");
                VerifySaved(cancel, cancel);
            }

            void VerifyHeldAltRelease(ToggleButton autoToggle, ToggleButton groupToggle)
            {
                // Like AltTabCallbackProbe, seed the state normally established by opening with
                // Alt+Tab. Calling AltTabPressed while hidden would send the foreground nudge.
                var openedByAltTab = type.GetField("_openedByAltTab", Hidden);
                var autoSwitchArmed = type.GetField("_altTabAutoSwitch", Hidden);
                var release = type.GetMethod("AltTabReleased", Hidden).CreateDelegate<Action<bool>>(panel);
                Click(autoToggle); // Arm future gestures through the real setting.
                foreach (var (toggle, releaseQueued) in new[] { (privacy, false), (privacy, true), (groupToggle, false), (autoToggle, true) })
                {
                    // Keep the replay side-effect free even if the regression tries to commit.
                    foreach (var visibleList in Lists())
                        visibleList.SelectedItems.Clear();
                    search.IsEnabled = false;
                    openedByAltTab.SetValue(panel, true);
                    autoSwitchArmed.SetValue(panel, true);
                    if (releaseQueued)
                        release(false);
                    Click(toggle);
                    Require(panel.IsVisible && panel.Opacity > 0 && search.IsEnabled && search.Text == Query,
                        $"{toggle.Name}: clicking in the armed gesture unlocks search without committing");
                    if (!releaseQueued)
                        release(false);
                    Drain(panel);
                    Require(panel.IsVisible && panel.Opacity > 0, $"{toggle.Name}: Alt release does not commit");
                }
                // Control case: an armed session without an intervening click still dismisses.
                VerifySaved(false, true);
                Click(autoToggle);
                openedByAltTab.SetValue(panel, true);
                autoSwitchArmed.SetValue(panel, true);
                release(false);
                Drain(panel);
                Require(!panel.IsVisible, "the release replay reaches the armed session when no toggle intervenes");
                Console.WriteLine("PASS: quick toggles unlock search and prevent queued or subsequent Alt release from committing");
            }
        }
        finally
        {
            app.Shutdown();
        }
    }

    private static void VerifyHeaderLayout(MainWindow panel, ToggleButton auto, ToggleButton group)
    {
        var help = Named<Button>(panel, "ShowHelpTextBlock");
        var theme = Named<Button>(panel, "QuickTheme");
        var title = Named<Grid>(panel, "HeaderTitle");
        var privacy = Named<ToggleButton>(panel, "QuickPrivacy");
        foreach (int width in new[] { 760, 240 })
        {
            panel.Width = width;
            Drain(panel);
            Require(Math.Abs(panel.ActualWidth - width) <= 1, $"the panel is laid out at {width} DIPs");
            var buttons = new FrameworkElement[] { auto, group, privacy, help, theme };
            var surface = Bounds(Named<Border>(panel, "Border"));
            var items = buttons.Append(title).ToArray();
            for (int i = 0; i < items.Length; i++)
            {
                var current = Bounds(items[i]);
                Require(items[i].IsVisible && current.Width > 0 && current.Height > 0 &&
                    surface.Left - 1 <= current.Left && surface.Right + 1 >= current.Right &&
                    surface.Top - 1 <= current.Top && surface.Bottom + 1 >= current.Bottom,
                    $"{width} DIPs: {items[i].Name} is fully inside the panel ({current}; panel {surface})");
                foreach (var previous in items.Take(i))
                {
                    var intersection = Rect.Intersect(Bounds(previous), current);
                    Require(intersection.IsEmpty || intersection.Width <= 1 || intersection.Height <= 1,
                        $"{width} DIPs: {items[i].Name} {current} does not overlap {previous.Name} {Bounds(previous)}");
                }
            }
            foreach (var toggle in new[] { auto, group, privacy })
            {
                Require(Visuals<Path>(toggle).Any(icon => icon.IsVisible && icon.ActualWidth > 0 && icon.ActualHeight > 0),
                    $"{width} DIPs: {toggle.Name} has a rendered icon");
                Require(Visuals<TextBlock>(toggle).Any(label => label.IsVisible && !string.IsNullOrWhiteSpace(label.Text)) == (width == 760),
                    $"{width} DIPs: {toggle.Name} shows its label only when the header has room");
            }
        }
        Console.WriteLine("PASS: 760 and 240 DIP header controls stay inside the panel without overlap; narrow actions show icons");

        Rect Bounds(FrameworkElement element) => element.TransformToAncestor(panel)
            .TransformBounds(new Rect(element.RenderSize));
    }

    private static IntPtr ShowFixture(string title)
    {
        var window = new Window { Title = title, Width = 300, Height = 120, ShowActivated = false };
        window.Show();
        return new WindowInteropHelper(window).Handle;
    }

    private static T Named<T>(FrameworkElement parent, string name) where T : FrameworkElement =>
        parent.FindName(name) as T ?? throw new InvalidOperationException($"FAIL: missing {typeof(T).Name} {name}");

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match)
            yield return match;
        if (root != null)
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(root, i)))
                    yield return child;
    }

    // Raising Click alone would bypass ToggleButton.OnClick and never toggle IsChecked.
    private static void Click(ButtonBase button) =>
        button.GetType().GetMethod("OnClick", Hidden).Invoke(button, null);

    private static void Drain(MainWindow panel)
    {
        panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        panel.UpdateLayout();
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + detail);
    }
}
