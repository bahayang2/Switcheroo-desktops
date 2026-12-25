using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Caching;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Serialization;
using Switcheroo;
using Switcheroo.Core;
using Switcheroo.Core.Highlighting;
using Switcheroo.Highlighting;
using Forms = System.Windows.Forms;
using MatchType = Switcheroo.Core.Highlighting.MatchType;

internal static class VisualCaptureProbe
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string[] Titles =
    [
        "Atlas — Project notes", "Orbit — Design review", "Atlas — Conference agenda",
        "Relay — Build queue", "Vela — Team calendar", "Harbor — Reference library"
    ];
    private static readonly string[] Processes = ["atlas", "orbit", "atlas", "relay", "vela", "harbor"];

    internal static int Run(string theme, string percent, string directory)
    {
        if (theme is not ("Light" or "Dark") || percent is not ("100" or "150"))
            throw new ArgumentException("visual-capture requires Light|Dark 100|150 <directory>");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture;
        Directory.CreateDirectory(directory);
        double scale = percent == "100" ? 1 : 1.5;
        var settings = ProbeProgram.Settings;
        settings["Theme"] = theme;
        settings["GroupAppWindows"] = false;
        settings["TwoColumnLayout"] = false;
        var rules = new List<HighlightRule>
        {
            new() { Id = "f717907c-017d-4170-ab00-000000000001", Name = "Orbit review",
                MatchType = MatchType.ProcessName, Argument = "orbit", ColorHex = "#FF227DBB", Marker = "🚀" },
            new() { Id = "f717907c-017d-4170-ab00-000000000002", Name = "Relay build",
                MatchType = MatchType.ProcessName, Argument = "relay", ColorHex = "#FFA66020", Marker = "⭐" }
        };
        using (var xml = new StringWriter())
        {
            new XmlSerializer(typeof(List<HighlightRule>)).Serialize(xml, rules);
            settings["HighlightRules"] = xml.ToString();
        }

        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var metadata = File.CreateText(Path.Combine(directory, "render.txt"));
        void Log(string value) { metadata.WriteLine(value); Console.WriteLine(value); }
        Log($"theme={theme} requested_scale={percent}% session_id={Process.GetCurrentProcess().SessionId} source={ProbeProgram.AppAssembly.Location}");
        Log($"assembly_sha256={Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(ProbeProgram.AppAssembly.Location)))}");
        MainWindow panel = null;
        var fixtures = new List<Window>();
        try
        {
            Theme.Apply();
            panel = new MainWindow();
            Finish(panel); // Drain the constructor's deferred Hide before installing fixtures.
            var tray = (Forms.NotifyIcon)Field(panel, "_notifyIcon").GetValue(panel);
            tray.Visible = false;

            var icon = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "icon.ico")));
            icon.Freeze();
            var desktop1 = new VirtualDesktop(new Guid("2ac19c66-4f90-4bc4-9231-000000000001"), "Desktop 1");
            var desktop2 = new VirtualDesktop(new Guid("2ac19c66-4f90-4bc4-9231-000000000002"), "Desktop 2");
            var desktopIds = (Dictionary<IntPtr, Guid?>)Field(panel, "_searchDesktopIds").GetValue(panel);
            desktopIds.Clear();
            var rows = new List<AppWindowViewModel>();
            for (int i = 0; i < Titles.Length; i++)
            {
                var fixture = new Window { Title = Titles[i], ShowInTaskbar = false, ShowActivated = false };
                fixtures.Add(fixture);
                var handle = new WindowInteropHelper(fixture).EnsureHandle();
                var window = new AppWindow(handle);
                MemoryCache.Default.Set($"IconImage-{handle}-{Environment.ProcessId}-longCache", icon, DateTimeOffset.MaxValue);
                var row = new AppWindowViewModel(window) { FormattedTitle = Titles[i], FormattedProcessTitle = Processes[i] };
                row.ApplyHighlight(rules.FirstOrDefault(rule => rule.Argument == Processes[i]));
                Property(row, "IsPinned").SetValue(row, i == 0);
                Property(row, "ShortcutDigit").SetValue(row, i switch { 0 or 2 => 0, 1 => 2, 4 => 4, _ => (int?)null });
                // The display/process labels are fixtures; the actual Win32 title is used by search.
                Require(row.WindowTitle == Titles[i], "Owned HWND lost its fixture title.");
                rows.Add(row);
                desktopIds[handle] = i < 4 ? desktop1.Id : desktop2.Id;
            }

            Field(panel, "_unfilteredWindowList").SetValue(panel, rows);
            Field(panel, "_foregroundWindow").SetValue(panel, null);
            Invoke(panel, "RebuildDesktopColumns", (object)new[] { desktop1, desktop2 });
            var columns = ((IEnumerable)Field(panel, "_desktopColumns").GetValue(panel)).Cast<object>().ToArray();
            var lists = columns.Select(column => (ListBox)Property(column, "ListBox").GetValue(column)).ToArray();
            for (int i = 0; i < columns.Length; i++)
            {
                var model = rows.Where(row => desktopIds[row.HWnd] == (i == 0 ? desktop1.Id : desktop2.Id)).ToList();
                Property(columns[i], "DisplayOrder").SetValue(columns[i], model);
                var target = (IList)Property(columns[i], "Windows").GetValue(columns[i]);
                foreach (var row in model) target.Add(row);
            }

            panel.Width = 760;
            panel.Height = 330;
            panel.Topmost = false;
            panel.Opacity = 1;
            Show(panel);
            var search = (TextBox)panel.FindName("tb");
            Require(string.IsNullOrEmpty(search.Text), "Switcher fixture must begin without a query.");
            lists[0].SelectedItem = rows[1];
            Finish(panel);
            Require(lists[0].Items.Count == 4 && lists[1].Items.Count == 2 && lists[0].SelectedItem == rows[1],
                "Switcher must render the expected fixture rows and selection.");
            var rowItem = (ListBoxItem)lists[0].ItemContainerGenerator.ContainerFromItem(rows[1]);
            Require(rowItem?.IsSelected == true && rowItem.ActualHeight > 0, "Selected row is not laid out.");
            Log(FormattableString.Invariant($"selected_row_dip={rowItem.ActualWidth:F2}x{rowItem.ActualHeight:F2}"));
            SaveWindow(panel, "switcher-selected");

            var menu = rowItem.ContextMenu;
            Require(menu != null, "Selected row has no production context menu.");
            try { Invoke(panel, "ListBoxItem_ContextMenuOpening", rowItem, null); }
            catch (TargetInvocationException error) when (error.InnerException is UnauthorizedAccessException &&
                Process.GetCurrentProcess().SessionId == 0)
            {
                // Session 0 cannot query the real shell's virtual desktop ID. Keep the real
                // menu surface; only its inaccessible Move action is disabled in the fixture.
                var move = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "MoveDesktop"));
                move.IsEnabled = false;
                Log("row-menu MoveDesktop unavailable: shell denied access in Session 0");
            }
            menu.PlacementTarget = rowItem;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
            try
            {
                Finish(menu);
                var commands = menu.Items.OfType<MenuItem>();
                Require(menu.IsOpen &&
                    commands.Any(item => Equals(item.Tag, "PinUnpin") && Equals(item.Header, "Pin application")) &&
                    commands.Any(item => Equals(item.Tag, "PinWindow") && Equals(item.Header, "Pin this window")),
                    "Production row menu did not open with populated actions.");
                // Popup is a separate HWND; capture its own visual, not the screen under it.
                SaveVisual(menu, "switcher-row-menu");
            }
            finally { menu.IsOpen = false; }

            // Set the actual search box and verify the production filter consumed only the fixture rows.
            search.IsEnabled = true;
            search.Text = "Atlas";
            Finish(panel);
            Require(lists[0].Items.Cast<object>().SequenceEqual(new object[] { rows[0], rows[2] }) &&
                lists[1].Items.Count == 0, "Search must yield only the two Atlas fixture rows.");
            SaveWindow(panel, "switcher-search");

            search.Text = "Zebra";
            Finish(panel);
            Require(lists.All(list => list.Items.Count == 0), "Empty search fixture must return zero windows.");
            SaveWindow(panel, "switcher-empty-search");

            var help = (FrameworkElement)panel.FindName("HelpPanel");
            if (panel.FindName("HelpPopup") is Popup popup)
            {
                ((Button)panel.FindName("ShowHelpTextBlock")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Finish(panel);
                Require(popup.IsOpen && help.IsVisible, "The help button did not open the production popup.");
                SaveVisual(help, "switcher-help");
                popup.IsOpen = false;
            }
            else
            {
                Invoke(panel, "ShowHelpTextBlock_OnPreviewMouseDown", null, null);
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                Dispatcher.PushFrame(frame);
                Finish(panel);
                Require(help.IsVisible && help.ActualHeight > 0, "The legacy help strip did not expand.");
                SaveWindow(panel, "switcher-help");
            }
            panel.Hide();

            var options = new OptionsWindow();
            try
            {
                Show(options);
                var shortcutTab = (TabControl)options.FindName("OptionsTabs");
                PopulateShortcutFixture(options, rows[0].HWnd, rows[1].HWnd, rows[4].HWnd);
                foreach (var tab in shortcutTab.Items.OfType<TabItem>().Where(tab => tab.IsVisible))
                {
                    var label = ((string)tab.Header).Replace("_", "").ToLowerInvariant();
                    shortcutTab.SelectedItem = tab;
                    Finish(options);
                    SaveWindow(options, "options-" + (label == "app shortcuts" ? "shortcuts" : label.Replace(' ', '-')));
                }
                shortcutTab.SelectedItem = shortcutTab.Items.OfType<TabItem>().Single(tab =>
                    (tab.Header as string)?.Replace("_", "").Contains("App shortcut", StringComparison.OrdinalIgnoreCase) == true);
                Finish(options);
                var itemHost = (ItemsControl)options.FindName("AppShortcutRows");
                Require(itemHost.Items.Count >= 10 && IsVisibleThrough(itemHost, options),
                    "Production Options shortcuts tab did not render the fixture list.");
                var scroller = (ScrollViewer)options.FindName("ShortcutListScroll");
                var page = (ScrollViewer)options.FindName("ShortcutPageScroll");
                var language = ProbeProgram.AppAssembly.GetType("Switcheroo.UiStrings", true)
                    .GetMethod("Apply", BindingFlags.Static | BindingFlags.NonPublic);
                foreach (string locale in new[] { "zh-TW", "en" })
                {
                    language.Invoke(null, [locale]);
                    foreach (int height in new[] { 250, 760, 640 })
                    {
                        options.Height = height;
                        Finish(options);
                        Log(FormattableString.Invariant($"shortcuts {locale} height={options.ActualHeight} viewport={scroller.ViewportHeight} outer={page.ScrollableHeight}"));
                        Require(scroller.ViewportHeight >= 159 && scroller.ScrollableHeight > 0,
                            "Shortcut assignments lost their independent scroll area.");
                        if (height == 250)
                            Require(page.ScrollableHeight > 0, "Short pages must scroll to the assignment help.");
                        else if (options.ActualHeight >= 639 && options.ActualWidth >= 539)
                            Require(page.ScrollableHeight <= 1 && scroller.ViewportHeight >= 190,
                                "The assignment list must use spare space without pushing the help offscreen.");
                        if (height == 640 && locale == "zh-TW") SaveWindow(options, "options-shortcuts-zh");
                    }
                }
            }
            finally { options.Close(); }

            var service = new HighlightService();
            Require(service.Rules.Count == rules.Count, "Highlight fixture did not load from isolated settings.");
            var editor = new HighlightConfigWindow(service);
            WithDialog(editor, "highlight-editor", () =>
            {
                editor.SelectRule(service.Rules[0]);
                Finish(editor);
                var pattern = (TextBox)editor.FindName("TxtPattern");
                Require(pattern.Text == "orbit" && IsVisibleThrough(pattern, editor), "Highlight rule fixture not selected.");
            });
            WithDialog(new AboutWindow(), "about");
            if (percent == "100")
                CaptureTray(tray.ContextMenuStrip);
            Log("PASS visual-capture");
            return 0;
        }
        finally
        {
            panel?.Hide();
            foreach (var fixture in fixtures) fixture.Close();
            app.Shutdown();
        }

        void Show(Window window)
        {
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -16000;
            window.Top = -16000;
            window.Show();
            Finish(window);
        }

        void WithDialog(Window window, string name, Action prepare = null)
        {
            try
            {
                Show(window);
                prepare?.Invoke();
                SaveWindow(window, name);
            }
            finally { window.Close(); }
        }

        void SaveWindow(Window window, string name)
        {
            var client = (FrameworkElement)window.Content;
            var root = (Visual)PresentationSource.FromVisual(client).RootVisual;
            // Layout at a controlled WPF visual DPI without a system scale change or a synthetic monitor.
            VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
            Finish(window);
            SaveVisual(client, name);
        }

        void SaveVisual(FrameworkElement visual, string name)
        {
            var source = PresentationSource.FromVisual(visual);
            var root = (Visual)(source?.RootVisual ?? throw new InvalidOperationException("Visual has no presentation source: " + name));
            VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
            Finish(visual);
            var dpi = VisualTreeHelper.GetDpi(visual);
            Require(Math.Abs(dpi.DpiScaleX - scale) < 0.001 && Math.Abs(dpi.DpiScaleY - scale) < 0.001,
                "Requested DPI did not reach the production visual: " + name);
            int width = (int)Math.Ceiling(visual.ActualWidth * scale);
            int height = (int)Math.Ceiling(visual.ActualHeight * scale);
            Require(width >= 50 && height >= 50, "Visual too small: " + name);
            var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            // Map the exact client rectangle (excluding layout offsets from its Window/Popup parent).
            var image = new DrawingVisual();
            using (var drawing = image.RenderOpen())
            {
                var bounds = new Rect(0, 0, visual.ActualWidth, visual.ActualHeight);
                var offset = VisualTreeHelper.GetOffset(visual);
                var brush = new VisualBrush(visual)
                {
                    Viewbox = new Rect(offset.X, offset.Y, bounds.Width, bounds.Height),
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewport = bounds, ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None
                };
                drawing.DrawRectangle(visual.TryFindResource("WindowBackgroundBrush") as Brush ?? Brushes.Transparent, null, bounds);
                drawing.DrawRectangle(brush, null, bounds);
            }
            bitmap.Render(image);
            var pixels = new byte[width * height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);
            Require(Enumerable.Range(1, width * height - 1).Any(i =>
                pixels[i * 4] != pixels[0] || pixels[i * 4 + 1] != pixels[1] || pixels[i * 4 + 2] != pixels[2]),
                "Rendered a flat/blank capture: " + name);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(directory, name + ".png"));
            encoder.Save(stream);
            Log(FormattableString.Invariant($"{name} client_dip={visual.ActualWidth:F2}x{visual.ActualHeight:F2} png_px={width}x{height} visual_dpi={dpi.PixelsPerInchX:F0} hwnd_dpi={source.CompositionTarget.TransformToDevice.M11 * 96:F0}"));
        }

        void CaptureTray(Forms.ContextMenuStrip menu)
        {
            // The icon stays hidden. Render the application-owned ToolStrip, not Explorer.
            menu.Show(new System.Drawing.Point(-16000, -16000));
            try
            {
                menu.Items.OfType<Forms.ToolStripMenuItem>()
                    .Single(item => item.Text.Replace("&", "") == "Run on Startup").Checked = false;
                menu.PerformLayout();
                Require(menu.Visible && menu.Width >= 50 && menu.Height >= 50, "Tray menu did not lay out.");
                using var bitmap = new System.Drawing.Bitmap(menu.Width, menu.Height);
                menu.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height));
                var first = bitmap.GetPixel(0, 0);
                Require(Enumerable.Range(0, bitmap.Height).Any(y => bitmap.GetPixel(bitmap.Width / 2, y) != first),
                    "Tray menu rendered a blank image.");
                bitmap.Save(Path.Combine(directory, "tray-menu.png"), System.Drawing.Imaging.ImageFormat.Png);
                Log($"tray-menu png_px={bitmap.Width}x{bitmap.Height} hwnd_dpi={menu.DeviceDpi} native_WinForms");
            }
            finally { menu.Close(); }
        }
    }

    private static void PopulateShortcutFixture(OptionsWindow options, IntPtr atlas, IntPtr orbit, IntPtr vela)
    {
        var host = (ItemsControl)options.FindName("AppShortcutRows");
        var appType = typeof(OptionsWindow).GetNestedType("ShortcutApp", BindingFlags.NonPublic);
        var rowType = typeof(OptionsWindow).GetNestedType("ShortcutRow", BindingFlags.NonPublic);
        var slots = typeof(OptionsWindow).Assembly.GetType("Switcheroo.AppShortcuts", true).GetProperty("DisplaySlots",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as IEnumerable<int>;
        Require(slots != null && appType != null && rowType != null, "Options shortcut model changed; update fixture.");
        var choices = Array.CreateInstance(appType, 4);
        string[] names = ["Not assigned", "Atlas Notes", "Orbit Studio", "Vela Calendar"];
        IntPtr[] handles = [IntPtr.Zero, atlas, orbit, vela];
        for (int i = 0; i < names.Length; i++)
            choices.SetValue(Activator.CreateInstance(appType, i == 0 ? "" : names[i],
                i == 0 ? null : names[i], handles[i]), i);
        var fixture = slots.Select(slot => Activator.CreateInstance(rowType, slot, choices,
            choices.GetValue(slot switch { 0 => 1, 2 => 2, 4 => 3, _ => 0 }))).ToArray();
        host.ItemsSource = fixture; // Before dispatcher Loaded/auto-discovery; no chooser records from the real desktop.
        if (options.FindName("ShortcutKeyPicker") is ComboBox picker)
        {
            picker.ItemsSource = fixture;
            picker.SelectedIndex = 1;
        }
    }

    private static bool IsVisibleThrough(FrameworkElement visual, Window window) =>
        visual.IsVisible && visual.ActualWidth > 0 && visual.ActualHeight > 0 && visual.IsDescendantOf(window);

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    private static void Finish(FrameworkElement root)
    {
        root.UpdateLayout();
        root.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        root.UpdateLayout();
    }

    private static FieldInfo Field(object target, string name) => target.GetType().GetField(name, Hidden)
        ?? throw new MissingFieldException(target.GetType().Name, name);

    private static PropertyInfo Property(object target, string name) =>
        target.GetType().GetProperty(name, Hidden | BindingFlags.Public) ?? throw new MissingMemberException(target.GetType().Name, name);

    private static void Invoke(object target, string name, params object[] args) =>
        (target.GetType().GetMethod(name, Hidden) ?? throw new MissingMethodException(target.GetType().Name, name)).Invoke(target, args);

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
