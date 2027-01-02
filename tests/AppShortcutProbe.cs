using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ManagedWinapi;
using ManagedWinapi.Hooks;
using Switcheroo;
using Switcheroo.Core;
using Keys = System.Windows.Forms.Keys;

internal static class AppShortcutProbe
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Setting = "AppShortcutProcesses";

    internal static int Run(bool plainAltTab = false, bool capsLock = false)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardInput = true };
        start.ArgumentList.Add(typeof(AppShortcutProbe).Assembly.Location);
        start.ArgumentList.Add("app-shortcut-fixture");
        using var child = Process.Start(start);
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Theme.Apply();
        var a = Fixture("Switcheroo shortcut fixture A");
        var b = Fixture("Switcheroo shortcut fixture B");
        var alt = new KeyboardKey(Keys.LMenu);
        bool held = false;
        app.Dispatcher.InvokeAsync(async () =>
        {
            int exit = 0;
            try
            {
                await WaitFor(() => { child.Refresh(); return child.MainWindowHandle != IntPtr.Zero; }, "child fixture window");
                var c = child.MainWindowHandle;
                var ownKey = Process.GetCurrentProcess().ProcessName;
                var childKey = child.ProcessName;
                var settings = ProbeProgram.Settings;
                // Install before the production hook: any injected Tab-down reaching
                // this older hook has escaped suppression, even if the panel opens.
                bool sawAlt = false, leakedTab = false;
                using var downstream = new LowLevelKeyboardHook();
                downstream.MessageIntercepted += (LowLevelMessage message, ref bool _) =>
                {
                    if (message is LowLevelKeyboardMessage key && key.Message is 0x0100 or 0x0104 &&
                        (key.Flags & 0x10) != 0)
                    {
                        if (key.VirtualKeyCode == (int)Keys.LMenu) sawAlt = true;
                        if (held && key.VirtualKeyCode == (int)Keys.Tab) leakedTab = true;
                    }
                };
                downstream.StartHook();
                var panel = new MainWindow();
                app.MainWindow = panel;
                var trace = new List<string>();
                panel.Activated += (_, _) => trace.Add("activated");
                panel.IsVisibleChanged += (_, _) => trace.Add($"visible={panel.IsVisible}, opacity={panel.Opacity}, alt={alt.AsyncState}");
                panel.Deactivated += (_, _) => trace.Add($"deactivated to 0x{GetForegroundWindow():X}");
                foreach (var evt in new[] { System.Windows.Input.Keyboard.PreviewKeyDownEvent, System.Windows.Input.Keyboard.PreviewKeyUpEvent })
                    panel.AddHandler(evt, new System.Windows.Input.KeyEventHandler((_, e) =>
                        trace.Add($"{evt.Name} {e.Key}/{e.SystemKey} {e.Handled} {System.Windows.Input.Keyboard.Modifiers}")), true);
                var type = typeof(MainWindow);
                var hook = (AltTabHook)type.GetField("_altTabHook", Hidden).GetValue(panel);
                var pressed = type.GetMethod("AltTabPressed", Hidden).CreateDelegate<AltTabHookEventHandler>(panel);
                var hide = type.GetMethod("HideWindow", Hidden).CreateDelegate<Action<Action>>(panel);
                var selected = type.GetMethod("GetSelectedWindowHandle", Hidden);
                var search = (TextBox)panel.FindName("tb");
                a.Show();
                b.Show();
                var ah = Handle(a);
                var bh = Handle(b);
                ProbeProgram.LimitAltTab(hook, ah, bh, c, new WindowInteropHelper(panel).EnsureHandle());
                hook.Pressed -= pressed;
                hook.Pressed += (sender, args) =>
                {
                    var foreground = GetForegroundWindow();
                    trace.Add($"Tab queued: owned={foreground == ah || foreground == bh || foreground == c || foreground == Handle(panel)}, visible={panel.IsVisible}");
                    if (foreground == ah || foreground == bh || foreground == c || foreground == Handle(panel))
                        pressed(sender, args);
                };

                settings["AltTabHook"] = true;
                IntPtr Selected() => (IntPtr)selected.Invoke(panel, null);
                if (capsLock)
                {
                    settings["AutoSwitch"] = true;
                    settings["GroupAppWindows"] = false;
                    bool original = Locked();
                    try
                    {
                        foreach (bool start in new[] { original, !original })
                        {
                            await Activate(a, ah);
                            await SetLock(start);
                            await OpenFrom(ah);
                            var lists = (System.Collections.IList)type.GetField("_visibleListBoxes", Hidden).GetValue(panel);
                            var list = (ListBox)lists[(int)type.GetField("_activeColumnIndex", Hidden).GetValue(panel)];
                            Require(list.Items.Count >= 3 && list.SelectedIndex == (start ? list.Items.Count - 1 : 1),
                                $"initial CapsLock={start}: selected {list.SelectedIndex} of {list.Items.Count}");
                            Console.WriteLine($"PASS: initial CapsLock={start}: row {list.SelectedIndex} of {list.Items.Count}");
                            var originalRows = list.ItemsSource;
                            list.ItemsSource = list.Items.OfType<AppWindowViewModel>()
                                .Where(row => row.HWnd == ah || row.HWnd == bh || row.HWnd == c)
                                .OrderByDescending(row => row.HWnd == ah).ToArray();
                            Require(list.Items.Count == 3, "all three owned windows share a desktop");
                            list.SelectedIndex = 0;
                            foreach (var (on, expected) in new[] { (true, 2), (true, 1), (false, 2), (false, 0), (true, 2) })
                            {
                                await SetLock(on);
                                Require(IsPanelForeground() && (alt.AsyncState & 0x8000) != 0, "same panel with Alt held");
                                Tap(Keys.Tab);
                                await WaitFor(() => list.SelectedIndex == expected, $"CapsLock={on}: expected row {expected}");
                                Require(Locked() == on && !leakedTab, "Tab preserves Caps Lock and is suppressed");
                                Console.WriteLine($"PASS: held Alt, CapsLock={on}: row {list.SelectedIndex}");
                            }
                            var target = Selected();
                            Require(IsPanelForeground() && (target == bh || target == c), "only commit a different owned fixture");
                            alt.Release();
                            held = false;
                            await WaitFor(() => !panel.IsVisible && GetForegroundWindow() == target, "Alt release commits reverse selection");
                            list.ItemsSource = originalRows;
                            Console.WriteLine("PASS: Alt release foregrounds a different selected fixture and dismisses the panel");
                        }
                    }
                    finally
                    {
                        if (Locked() != original)
                        {
                            if (!IsPanelForeground()) await Activate(a, ah);
                            await SetLock(original);
                        }
                    }
                    return;

                    static bool Locked() => System.Windows.Forms.Control.IsKeyLocked(Keys.CapsLock);
                    async Task SetLock(bool on)
                    {
                        if (Locked() == on) return;
                        Require(IsPanelForeground() || GetForegroundWindow() == ah, "toggle Caps Lock only on an owned window");
                        Tap(Keys.CapsLock);
                        await WaitFor(() => Locked() == on, $"Windows Caps Lock={on}");
                    }
                }
                if (plainAltTab)
                {
                    settings["AutoSwitch"] = true;
                    settings["TwoColumnLayout"] = true;
                    settings[Setting] = new StringCollection { childKey, ownKey };
                    await Activate(a, ah);
                    await Activate(b, bh);
                    await Activate(c);
                    var source = c;
                    var activationEvents = new List<uint>();
                    using var activationObserver = new LowLevelKeyboardHook();
                    activationObserver.MessageIntercepted += (LowLevelMessage message, ref bool _) =>
                    {
                        const int injected = 0x10;
                        if (message is LowLevelKeyboardMessage key && key.VirtualKeyCode == 0 && key.ScanCode == 0 &&
                            (key.Flags & injected) != 0)
                            activationEvents.Add(key.KeyboardEventFlags);
                    };
                    activationObserver.StartHook();
                    foreach (var (presses, rapid, suppressWpfRelease) in new[]
                    {
                        (2, false, false), (3, false, false), (4, false, false), (4, true, false), (3, false, true)
                    })
                    {
                        if (suppressWpfRelease)
                        {
                            await Task.Delay(250); // Isolate this gesture from the previous foreground transition.
                            Require(type.GetField("_altTabDiagnostic", Hidden).GetValue(panel) == null, "tray diagnostic is off by default");
                            var tray = (System.Windows.Forms.NotifyIcon)type.GetField("_notifyIcon", Hidden).GetValue(panel);
                            var diagnostic = tray.ContextMenuStrip.Items.OfType<System.Windows.Forms.ToolStripMenuItem>()
                                .Single(item => item.Text == "Alt+Tab &diagnostic");
                            ((System.Windows.Forms.ToolStripMenuItem)diagnostic.DropDownItems[0]).PerformClick();
                        }
                        trace.Clear();
                        activationEvents.Clear();
                        await OpenFrom(source);
                        await WaitFor(() => activationEvents.Count >= 2, "legacy neutral activation input is sent even while Alt is held");
                        Require(activationEvents.SequenceEqual(new uint[] { 0, 2 }) && (alt.AsyncState & 0x8000) != 0,
                            "activation emits one neutral press/release without releasing the held Alt key");
                        var list = ((System.Collections.IEnumerable)type.GetField("_listBoxes", Hidden).GetValue(panel))
                            .Cast<ListBox>().Single(list => list.Items.OfType<AppWindowViewModel>().Any(row => row.HWnd == c));
                        list.ItemsSource = list.Items.OfType<AppWindowViewModel>()
                            .Where(row => row.HWnd == c || row.HWnd == ah || row.HWnd == bh).ToArray();
                        Require(list.Items.Count == 3, "all three owned windows share a desktop");
                        list.SelectedIndex = 0;
                        int step = System.Windows.Forms.Control.IsKeyLocked(Keys.CapsLock) ? -1 : 1;
                        int expectedIndex = 0;
                        for (int i = 1; i < presses; i++)
                        {
                            Require(IsPanelForeground(), $"only send Tab to the foreground probe panel; leaked={leakedTab}\n" + string.Join("\n", trace));
                            Tap(Keys.Tab);
                            expectedIndex = (expectedIndex + step + list.Items.Count) % list.Items.Count;
                            if (!rapid)
                                await WaitFor(() => list.SelectedIndex == expectedIndex, $"Alt+Tab advances on press {i + 1}");
                        }
                        var target = ((AppWindowViewModel)list.Items[expectedIndex]).HWnd;
                        Require(target == ah || target == bh || target == c, "only commit an owned fixture");
                        bool suppressed = false;
                        void Filter(ref MSG message, ref bool handled)
                        {
                            if (message.hwnd == Handle(panel) && message.message is (0x0101 or 0x0105) &&
                                (Keys)message.wParam.ToInt32() is (Keys.Menu or Keys.LMenu))
                            {
                                suppressed = true;
                                handled = true;
                            }
                        }
                        Require(IsPanelForeground(), "panel stays in the foreground while Alt is held");
                        if (suppressWpfRelease)
                            ComponentDispatcher.ThreadFilterMessage += Filter;
                        try
                        {
                            alt.Release();
                            held = false;
                            await WaitFor(() => !panel.IsVisible && GetForegroundWindow() == target,
                                $"{presses} plain Alt+Tab presses: release must foreground the selection and dismiss the panel");
                            if (suppressWpfRelease)
                                Require(suppressed && !trace.Any(entry => entry.StartsWith("PreviewKeyUp") && entry.Contains("LeftAlt")),
                                    "the panel received no WPF Alt release");
                        }
                        catch
                        {
                            Console.Error.WriteLine($"VISIBLE={panel.IsVisible} SELECTED_FOREGROUND={GetForegroundWindow() == target} WPF_SUPPRESSED={suppressed}\n" + string.Join("\n", trace));
                            throw;
                        }
                        finally { ComponentDispatcher.ThreadFilterMessage -= Filter; }
                        Require(!leakedTab, "Alt+Tab must not reach the downstream Windows hook");
                        Console.WriteLine($"PASS: {presses} plain Alt+Tab presses (rapid={rapid}, WPF_RELEASE_SUPPRESSED={suppressed}); releasing Alt foregrounds the selected window and dismisses the panel");
                        if (suppressWpfRelease)
                        {
                            var reportField = type.GetField("_altTabDiagnosticReport", Hidden);
                            await WaitFor(() => reportField.GetValue(panel) is string, "diagnostic ends after one gesture");
                            var report = (string)reportField.GetValue(panel);
                            Require(report.Contains("Native release=True; WPF preview release=False; activation requests=1") &&
                                report.Contains("Target foreground observed at the end") && !report.Contains(a.Title) &&
                                !report.Contains(b.Title) && !report.Contains("fixture C") &&
                                type.GetField("_altTabDiagnostic", Hidden).GetValue(panel) == null,
                                "one-gesture diagnostic distinguishes native fallback and foreground success without app titles");
                            Console.WriteLine("PASS: opt-in tray diagnostic reports one native fallback without exposing fixture titles");
                        }
                        source = target;
                    }

                    await Activate(a, ah);
                    await OpenFrom(ah);
                    var activeLists = (System.Collections.IList)type.GetField("_visibleListBoxes", Hidden).GetValue(panel);
                    var activeIndex = (int)type.GetField("_activeColumnIndex", Hidden).GetValue(panel);
                    var activeList = (ListBox)activeLists[activeIndex];
                    activeList.ItemsSource = activeList.Items.OfType<AppWindowViewModel>()
                        .Where(row => row.HWnd == ah || row.HWnd == bh).ToArray();
                    activeList.SelectedItem = activeList.Items.OfType<AppWindowViewModel>().Single(row => row.HWnd == bh);
                    Require(Selected() == bh, "only commit the owned fixture B");

                    // Recreate the state where the panel is logically active, but Windows still has the source in front.
                    var onDeactivated = type.GetMethod("MainWindow_OnLostFocus", Hidden).CreateDelegate<EventHandler>(panel);
                    panel.Deactivated -= onDeactivated;
                    bool sourceRestoredOnHide = false;
                    void RestoreSourceOnHide(object sender, DependencyPropertyChangedEventArgs args)
                    {
                        if (!panel.IsVisible)
                        {
                            a.Activate();
                            sourceRestoredOnHide = GetForegroundWindow() == ah;
                        }
                    }
                    try
                    {
                        a.Activate();
                        await WaitFor(() => GetForegroundWindow() == ah && panel.IsVisible,
                            "source continues to own foreground before Alt release");
                        panel.IsVisibleChanged += RestoreSourceOnHide;
                        alt.Release();
                        held = false;
                        await WaitFor(() => !panel.IsVisible, "native Alt release dismisses the non-foreground panel");
                        await Task.Delay(300);
                        Require(sourceRestoredOnHide, "dismissal restored the original foreground fixture");
                        Require(GetForegroundWindow() == bh,
                            "after hiding restores the source, the selected fixture must be the final foreground");
                    }
                    finally
                    {
                        panel.IsVisibleChanged -= RestoreSourceOnHide;
                        panel.Deactivated += onDeactivated;
                    }
                    Console.WriteLine("PASS: with a non-foreground panel, Alt release keeps selection foreground after dismissal restores the source");

                    ProbeProgram.ShowPanel(panel);
                    await WaitFor(IsPanelForeground, "panel owns foreground before manual switch");
                    var manualList = (ListBox)((System.Collections.IList)type.GetField("_visibleListBoxes", Hidden).GetValue(panel))[
                        (int)type.GetField("_activeColumnIndex", Hidden).GetValue(panel)];
                    manualList.SelectedItem = manualList.Items.OfType<AppWindowViewModel>().Single(row => row.HWnd == ah);
                    Require(Selected() == ah, "only manually commit the owned fixture A");
                    MainWindow.SwitchToWindowCommand.Execute(null, panel);
                    await WaitFor(() => !panel.IsVisible && GetForegroundWindow() == ah, "manual switch foregrounds A and hides the panel");
                    Console.WriteLine("PASS: the manual switch command still foregrounds the selected fixture and dismisses the panel");
                    return;
                }
                await CheckOptions(childKey);
                var slots = (StringCollection)settings[Setting];
                slots[35] = ownKey;
                slots[4] = "Switcheroo-closed-app-fixture";
                settings[Setting] = slots;
                settings["AutoSwitch"] = true;
                // Put both same-app windows in the MRU history; a different process opens the panel.
                await Activate(a, ah);
                await Activate(b, bh);
                await Activate(c);
                await OpenFrom(c);
                await Select(Keys.Z, bh);
                await Select(Keys.Z, ah);
                await Select(Keys.Z, bh);
                await Select(Keys.D0, c);
                await Select(Keys.Z, bh);
                await Release(bh);
                Console.WriteLine("PASS: native Alt+Tab, Z and 0 routing, MRU cycle, deferred foreground switch");

                await Activate(c);
                await OpenFrom(c);
                await Select(Keys.Z, bh);
                Tap(Keys.F8);
                await WaitFor(() => TitleFormatter.Anonymize && search.IsEnabled, "F8 masks while holding Alt");
                var masked = Rows().Single(row => row.HWnd == bh);
                Require(IsPanelForeground() && Selected() == bh && masked.FormattedTitle == TitleFormatter.GetFakeTitle(bh.ToInt32()),
                    "F8 preserves the shortcut selection but hides its real title");
                alt.Release();
                held = false;
                await Task.Delay(120);
                Require(IsPanelForeground() && Selected() == bh, "privacy cancels the pending shortcut on Alt release");
                Tap(Keys.F8);
                await WaitFor(() => !TitleFormatter.Anonymize && masked.FormattedTitle == b.Title, "plain F8 restores titles");
                hide(null);
                await WaitFor(() => !panel.IsVisible, "panel hidden after the privacy gesture");
                Console.WriteLine("PASS: F8 masks during Alt+Tab, disarms Alt release and restores titles");

                await Activate(b, bh);
                await OpenFrom(bh);
                var ordinarySelection = Selected();
                await Select(Keys.D4, ordinarySelection);
                await Release(null);
                Require(search.IsEnabled && Selected() == ordinarySelection, "closed app keeps selection and restores search");
                hide(null);
                await WaitFor(() => !panel.IsVisible, "panel hidden before activating the next fixture");

                settings["AutoSwitch"] = false;
                settings["TwoColumnLayout"] = true;
                await Activate(c);
                await OpenFrom(c);
                search.Text = b.Title;
                Require(!Rows().Any(row => row.HWnd == c), "live query excludes the other app");
                await Select(Keys.D0, c);
                Require(search.Text.Length == 0 && Rows().Where(row => row.HWnd == ah || row.HWnd == bh)
                    .Select(row => row.ShortcutLabel).SequenceEqual(new[] { "Alt+Z", "Alt+Z" }),
                    "shortcut restores filtered rows and both same-app rows show the same label");
                await Select(Keys.D9, c);
                await Release(null);
                Require(Selected() == c, "an unassigned digit does not commit a previously chosen window");
                hide(null);
                await WaitFor(() => !panel.IsVisible, "panel hidden before activating the next fixture");
                await Activate(b, bh);
                await OpenFrom(bh);
                await Select(Keys.D0, c);
                await Release(c);
                // Finish the cross-process transition before starting the target-close case.
                await Task.Delay(250);
                Require(GetForegroundWindow() == c && !panel.IsVisible, "cross-process switch retains foreground");
                await Activate(b, bh);
                await OpenFrom(bh);
                await Select(Keys.Z, bh);
                b.Close();
                await Release(null);
                Console.WriteLine("PASS: filtered target in two-column mode, unassigned digit and target closing before Alt release");

                IEnumerable<AppWindowViewModel> Rows() => ((System.Collections.IEnumerable)type.GetField("_listBoxes", Hidden).GetValue(panel))
                    .Cast<ListBox>().SelectMany(list => list.Items.OfType<AppWindowViewModel>());

                async Task OpenFrom(IntPtr from)
                {
                    Require(GetForegroundWindow() == from && !panel.IsVisible && (alt.AsyncState & 0x8000) == 0,
                        "fixture owns foreground and physical Alt is idle before Alt+Tab");
                    sawAlt = false;
                    alt.Press();
                    held = true;
                    await WaitFor(() => (alt.AsyncState & 0x8000) != 0, "Alt held");
                    Require(sawAlt, "downstream observer receives the unblocked Alt key");
                    Require(GetForegroundWindow() == from, "fixture still owns foreground before Tab");
                    Tap(Keys.Tab);
                    try { await WaitFor(() => IsPanelForeground(), "production panel foreground after Alt+Tab"); }
                    catch
                    {
                        Console.Error.WriteLine($"visible={panel.IsVisible}, sourceForeground={GetForegroundWindow() == from}, alt={alt.AsyncState}\n" + string.Join("\n", trace));
                        throw;
                    }
                    Require(!leakedTab, "opening Alt+Tab must not reach the downstream Windows hook");
                }

                async Task Select(Keys digit, IntPtr target)
                {
                    Require(IsPanelForeground(), "only send a digit to the foreground probe panel");
                    Tap(digit);
                    await Task.Delay(120);
                    Require(IsPanelForeground() && Selected() == target,
                        $"{digit} should select 0x{target:X} without switching (selected 0x{Selected():X}, visible={panel.IsVisible}, " +
                        $"foreground=0x{GetForegroundWindow():X}, panel=0x{Handle(panel):X}, attempted={type.GetField("_shortcutAttempted", Hidden).GetValue(panel)})\n" +
                        $"fixtures A=0x{ah:X} B=0x{bh:X} C=0x{c:X}, foreground process={new AppWindow(GetForegroundWindow()).ProcessTitle}\n" +
                        string.Join("\n", trace));
                }

                async Task Release(IntPtr? target)
                {
                    Require(IsPanelForeground(), "only release onto the foreground probe panel");
                    Require((bool)type.GetField("_shortcutAttempted", Hidden).GetValue(panel), "digit took the production shortcut route");
                    if (target.HasValue)
                        Require(Selected() == target.Value, "only commit a fixture window");
                    alt.Release();
                    held = false;
                    if (target.HasValue)
                        await WaitFor(() => !panel.IsVisible && GetForegroundWindow() == target.Value, "fixture foreground after releasing Alt");
                    else
                    {
                        await Task.Delay(120);
                        Require(IsPanelForeground(), "Alt release with no valid target keeps the panel in the foreground");
                    }
                }

                bool IsPanelForeground() => panel.IsVisible && GetForegroundWindow() == Handle(panel);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                exit = 2;
            }
            finally
            {
                ProbeProgram.Settings["AltTabHook"] = false;
                if (held)
                {
                    app.MainWindow?.Hide();
                    alt.Release();
                }
                app.Shutdown(exit);
            }
        });
        try { return app.Run(); }
        finally
        {
            child.StandardInput.Close();
            if (!child.WaitForExit(5000))
                throw new InvalidOperationException("Shortcut fixture did not close after stdin EOF.");
        }
    }

    private static async Task CheckOptions(string childKey)
    {
        var settings = ProbeProgram.Settings;
        var options = new OptionsWindow { ShowActivated = false };
        var slots = OpenOptions();
        Require(slots.Select(slot => AutomationProperties.GetName(slot)).SequenceEqual(
            "1234567890ABCDEFGHIJKLMNOPQRSTUVWXYZ".Select(key => $"Alt+{key}")),
            "all digit and letter Options slots in keyboard order");
        object choice = slots[0].Items.Cast<object>().Single(item => Equals(Property(item, "Key"), childKey));
        slots[0].SelectedItem = choice;

        var keyPicker = (ComboBox)options.FindName("ShortcutKeyPicker");
        var assignmentList = (ScrollViewer)options.FindName("ShortcutListScroll");
        var optionsHandle = Handle(options);
        await Activate(options, optionsHandle);
        keyPicker.Focus();
        await WaitFor(() => keyPicker.IsKeyboardFocused, "jump key picker has keyboard focus");
        double topOffset = assignmentList.VerticalOffset;
        Require(!AssignmentInView(slots[35]), "Alt+Z starts outside the assignment viewport");
        TapIntoKeyPicker(Keys.Z);
        await WaitFor(() => keyPicker.SelectedIndex == 35, "typing Z selects Alt+Z in the jump picker");
        TapIntoKeyPicker(Keys.Enter);
        await WaitFor(() => slots[35].IsKeyboardFocused && AssignmentInView(slots[35]) &&
            assignmentList.VerticalOffset > topOffset, "Enter scrolls to and focuses the Alt+Z assignment");
        Require(Equals(Property(slots[0].SelectedItem, "Key"), childKey),
            "keyboard jump retains the offscreen Alt+1 draft");

        slots[35].SelectedItem = choice;
        Require(IsUnassigned(slots[0]), "moving an app clears its previous slot");
        var childName = (string)Property(choice, "Name");
        double letterOffset = assignmentList.VerticalOffset;
        keyPicker.SelectedIndex = 0;
        // Use the real Button.Click route without moving the user's pointer.
        ClickAppShortcutButton("_Edit key");
        await WaitFor(() => slots[0].IsKeyboardFocused && AssignmentInView(slots[0]) &&
            assignmentList.VerticalOffset < letterOffset, "Edit key scrolls back to and focuses the Alt+1 assignment");
        Require(IsUnassigned(slots[0]) && Equals(Property(slots[35].SelectedItem, "Key"), childKey),
            "button jump retains both the offscreen Alt+Z assignment and the cleared Alt+1 draft");

        ClickAppShortcutButton("_Refresh open apps");
        slots = AssignmentPickers();
        Require(keyPicker.SelectedIndex == 0 && IsUnassigned(slots[0]) &&
            Equals(Property(slots[35].SelectedItem, "Key"), childKey), "refresh retains the jump key and unsaved assignment draft");
        slots[35].BringIntoView();
        await WaitFor(() => Visuals<TextBlock>(slots[35]).Any(label => label.Text == childName) &&
            Visuals<Image>(slots[35]).Any(icon => icon.Source is BitmapSource { PixelWidth: > 0 }), "picker renders app name and an icon");
        Click("Ok");
        settings.Reload();
        Require(((StringCollection)settings[Setting])[35] == childKey, "letter assignment survives reloading the settings file");

        options = new OptionsWindow { ShowActivated = false };
        slots = OpenOptions();
        Require(Equals(Property(slots[35].SelectedItem, "Key"), childKey), "reopened Options shows the saved app");
        await ClearLastAssignment();
        Click("Cancel");
        settings.Reload();
        Require(((StringCollection)settings[Setting])[35] == childKey, "Cancel does not save a cleared shortcut");
        options = new OptionsWindow { ShowActivated = false };
        slots = OpenOptions();
        await ClearLastAssignment();
        Click("Ok");
        settings.Reload();
        Require(((StringCollection)settings[Setting])[35] == "", "clear persists when saved");
        options = new OptionsWindow { ShowActivated = false };
        slots = OpenOptions();
        slots[9].SelectedItem = slots[9].Items.Cast<object>().Single(item => Equals(Property(item, "Key"), childKey));
        Click("Ok");
        settings.Reload();
        Console.WriteLine("PASS: keyboard and button jump scroll and focus, draft retention, digit and letter slots, app name and icon, reassign, clear, cancel and reload");

        async Task ClearLastAssignment()
        {
            var handle = Handle(options);
            await Activate(options, handle);
            var picker = slots[35];
            picker.BringIntoView();
            picker.Focus();
            Require(AutomationProperties.GetHelpText(picker).Contains("Delete"), "assignment exposes the Delete command");
            picker.IsDropDownOpen = true;
            picker.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(picker), 0, Key.Delete)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Require(Equals(Property(picker.SelectedItem, "Key"), childKey), "Delete must not clear an open list");
            picker.IsDropDownOpen = false;
            picker.Focus();
            await WaitFor(() => GetForegroundWindow() == handle && picker.IsKeyboardFocused &&
                Keyboard.Modifiers == ModifierKeys.None && !picker.IsDropDownOpen, "Alt+Z assignment has focus before Delete");
            Tap(Keys.Delete);
            await WaitFor(() => IsUnassigned(picker) && picker.IsKeyboardFocused,
                "Delete clears the focused assignment without moving focus");
        }
        ComboBox[] OpenOptions()
        {
            options.Show();
            ((TabControl)options.FindName("OptionsTabs")).SelectedIndex = 1;
            return AssignmentPickers();
        }
        ComboBox[] AssignmentPickers()
        {
            options.UpdateLayout();
            return Visuals<ComboBox>((ItemsControl)options.FindName("AppShortcutRows")).ToArray();
        }
        void TapIntoKeyPicker(Keys key)
        {
            Require(GetForegroundWindow() == optionsHandle && keyPicker.IsKeyboardFocused &&
                Keyboard.Modifiers == ModifierKeys.None, $"owned Options key picker has unmodified input before {key}");
            Tap(key);
        }
        bool AssignmentInView(ComboBox picker)
        {
            double y = picker.TranslatePoint(new Point(), assignmentList).Y;
            return picker.ActualHeight > 0 && y >= -1 && y + picker.ActualHeight <= assignmentList.ViewportHeight + 1;
        }
        void ClickAppShortcutButton(string content) =>
            Visuals<Button>(options).Single(button => Equals(button.Content, content)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Click(string key) => ((Button)options.FindName(key)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static bool IsUnassigned(ComboBox slot) => Equals(Property(slot.SelectedItem, "Key"), "");
    }

    internal static int RunFixture()
    {
        var app = new Application();
        var window = Fixture("Switcheroo shortcut fixture C");
        _ = Task.Run(() => { Console.In.ReadToEnd(); app.Dispatcher.InvokeAsync(() => app.Shutdown()); });
        return app.Run(window);
    }

    private static Window Fixture(string title) => new Window
    {
        Title = title, Width = 300, Height = 135, ShowActivated = false,
        Icon = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "icon.ico")))
    };

    private static async Task Activate(Window window, IntPtr handle)
    {
        ActivateFixture(window, handle);
        await Activate(handle);
    }

    internal static void ActivateFixture(Window window, IntPtr handle)
    {
        window.Activate();
        if (GetForegroundWindow() != handle)
        {
            // A background launch may need the foreground input queue to activate its own fixture.
            var source = GetWindowThreadProcessId(GetForegroundWindow(), out _);
            uint current = GetCurrentThreadId();
            if (source != 0 && source != current && AttachThreadInput(current, source, true))
            {
                try { window.Activate(); }
                finally { AttachThreadInput(current, source, false); }
            }
            if (GetForegroundWindow() != handle)
                Console.WriteLine("Click the owned fixture to give it foreground: " + window.Title);
        }
    }

    private static async Task Activate(IntPtr handle)
    {
        if (GetForegroundWindow() != handle)
            ManagedWinapi.Windows.SystemWindow.ForegroundWindow = new AppWindow(handle);
        await WaitFor(() => GetForegroundWindow() == handle, $"activate owned fixture 0x{handle:X} (foreground 0x{GetForegroundWindow():X})");
        await Task.Delay(80); // Allow the out-of-context foreground event to arrive.
    }

    private static async Task WaitFor(Func<bool> condition, string detail)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(5) && !condition())
            await Task.Delay(20);
        Require(condition(), detail);
    }

    private static void Tap(Keys key)
    {
        var keyboard = new KeyboardKey(key);
        keyboard.Press();
        keyboard.Release();
    }

        internal static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T element) yield return element;
            foreach (var descendant in Visuals<T>(child)) yield return descendant;
        }
    }

    private static object Property(object item, string name) => item.GetType().GetProperty(name).GetValue(item);
    private static IntPtr Handle(Window window) => new WindowInteropHelper(window).Handle;
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool AttachThreadInput(uint source, uint target, bool attach);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();
}
