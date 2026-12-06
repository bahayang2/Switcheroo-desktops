using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using Switcheroo;

internal static class MarkerLayoutProbe
{
    private const string LeftSetting = "MarkersOnLeft";
    private const string GapSetting = "MarkerIconGap";

    internal static int Run(string settingsPath, string captureDirectory)
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var settings = ProbeProgram.Settings;
        try
        {
            settings["Theme"] = "Light";
            Theme.Apply();
            var panel = new MainWindow();
            var grid = (Grid)panel.FindName("ColumnsGrid");
            var template = (DataTemplate)grid.Resources["WindowItemTemplate"];
            var rows = new StackPanel { Width = 270 };
            var host = new Window
            {
                Content = rows,
                SizeToContent = SizeToContent.WidthAndHeight,
                ShowActivated = false,
                Icon = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "icon.ico")))
            };
            var hwnd = new WindowInteropHelper(host).EnsureHandle();
            var empty = AddRow(new Row("Unmarked window", null, false, hwnd));
            var flag = AddRow(new Row("Flagged window", "🚩", false, hwnd));
            var pin = AddRow(new Row("Pinned window", null, true, hwnd));
            var both = AddRow(new Row("Pinned and highlighted", "⭐", true, hwnd, "Alt+3"));
            var custom = AddRow(new Row("Pinned with a long marker", "WWWWWWWW", true, hwnd, "Alt+0"));
            AddRow(new Row("Pinned with an empty marker", "", true, hwnd));
            host.Show();
            host.UpdateLayout();
            WaitForIcons(rows.Children.Cast<ContentControl>().Select(row => (Image)Part(row, "AppIcon")).ToArray());
            host.UpdateLayout();

            Require((bool)settings[LeftSetting] && (int)settings[GapSetting] == 10, "Defaults are left and 10 px.");
            Capture("left-default");
            CheckIconColumn("left default");
            CheckMarkerColumns("left default");
            foreach (ContentControl row in rows.Children)
                CheckGap(row, 10);
            CheckToggles("left");

            SaveOptions(true, "23");
            host.UpdateLayout();
            CheckIconColumn("left custom gap");
            CheckGap(both, 23);
            CheckSettingsFile(true, 23);
            Capture("left-custom");
            Console.WriteLine("PASS: Options applies and saves a custom 23 px gap");

            SaveOptions(false, "23");
            host.UpdateLayout();
            CheckIconColumn("right");
            CheckMarkerColumns("right");
            CheckToggles("right");
            var anchor = Part(both, "AppIcon");
            var right = Part(both, "WindowMarkers");
            Require(X(right, both) > X(anchor, both) + anchor.ActualWidth &&
                X(Part(both, "PinGlyph"), both) > X(Part(both, "HighlightMarker"), both),
                "Right-side layout restores the original right alignment and marker order.");
            CheckSettingsFile(false, 23);
            Capture("right-legacy");
            Console.WriteLine("PASS: right-side layout restores marker placement while retaining the custom gap");

            settings.Reload();
            Require(!(bool)settings[LeftSetting] && (int)settings[GapSetting] == 23,
                "Reload restores the saved right-side layout and custom gap.");
            settings["EnableHotKey"] = false;
            settings["AltTabHook"] = false;
            SaveOptions(true, "23");
            host.UpdateLayout();
            CheckGap(both, 23);
            Console.WriteLine("PASS: switching back to the left restores the saved 23 px gap");

            SaveOptions(true, "0");
            host.UpdateLayout();
            CheckIconColumn("left zero gap");
            CheckGap(both, 0);
            CheckSettingsFile(true, 0);
            Console.WriteLine("PASS: zero removes only the gap and is persisted");

            rows.Width = 150;
            SaveOptions(true, "23");
            host.UpdateLayout();
            CheckIconColumn("left narrow");
            CheckMarkerColumns("left narrow");
            CheckGap(custom, 23);
            Capture("left-narrow");

            rows.Width = 270;
            settings["Theme"] = "Dark";
            Theme.Apply();
            SaveOptions(true, "10");
            host.UpdateLayout();
            CheckIconColumn("left dark");
            CheckMarkerColumns("left dark");
            CheckGap(both, 10);
            Capture("left-dark");

            SaveOptions(false, "10");
            host.UpdateLayout();
            CheckIconColumn("right dark");
            CheckMarkerColumns("right dark");
            Capture("right-dark");
            host.Close();
            return 0;

            ContentControl AddRow(Row row)
            {
                var item = new ContentControl { Content = row, ContentTemplate = template };
                rows.Children.Add(item);
                return item;
            }

            FrameworkElement Part(ContentControl row, string name) =>
                (FrameworkElement)template.FindName(name, VisualTreeHelper.GetChild(row, 0) as ContentPresenter);

            void CheckGap(ContentControl row, int expected)
            {
                var marks = Part(row, "WindowMarkers");
                double gap = X(Part(row, "AppIcon"), row) - (X(marks, row) + marks.ActualWidth);
                Require(marks.ActualWidth > 0 && Math.Abs(gap - expected) <= 0.8,
                    $"{((Row)row.Content).FormattedTitle}: expected a {expected} px marker-to-icon gap; measured {gap} px.");
            }

            double CenterX(FrameworkElement element) => X(element, rows) + element.ActualWidth / 2;

            void CheckMarkerColumns(string layout)
            {
                foreach (ContentControl row in rows.Children)
                {
                    var data = (Row)row.Content;
                    var highlight = Part(row, "HighlightMarker");
                    var pinGlyph = Part(row, "PinGlyph");
                    var shortcut = (TextBlock)Part(row, "AppShortcutLabel");
                    Require(shortcut.Text == (data.ShortcutLabel ?? "") && Math.Abs(shortcut.ActualWidth - 39) < 0.8 &&
                        Math.Abs(CenterX(shortcut) - CenterX(Part(both, "AppShortcutLabel"))) < 0.01 &&
                        X(shortcut, rows) >= X(Part(pin, "PinGlyph"), rows) + Part(pin, "PinGlyph").ActualWidth,
                        $"{layout}: the shortcut must render in its own fixed column immediately after the pin, even when empty.");
                    CheckMarker(highlight, Part(flag, "HighlightMarker"), !string.IsNullOrEmpty(data.Marker), "highlight");
                    CheckMarker(pinGlyph, Part(pin, "PinGlyph"), data.IsPinned, "pin");
                    if (highlight.IsVisible && pinGlyph.IsVisible)
                        Require(X(highlight, rows) + highlight.ActualWidth <= X(pinGlyph, rows),
                            $"{layout}: a highlight marker must not overlap the pin.");

                    void CheckMarker(FrameworkElement part, FrameworkElement anchor, bool visible, string name)
                    {
                        Require(part.IsVisible == visible && (!visible || part.ActualWidth > 0),
                            $"{layout}, {data.FormattedTitle}: unexpected {name} visibility.");
                        if (visible)
                            Require(Math.Abs(CenterX(part) - CenterX(anchor)) < 0.01,
                                $"{layout}, {data.FormattedTitle}: {name} center x={CenterX(part):0.###}; expected {CenterX(anchor):0.###}.");
                    }
                }
                Console.WriteLine($"PASS: {layout}: highlight center x={CenterX(Part(flag, "HighlightMarker")):0.###}, " +
                    $"pin center x={CenterX(Part(pin, "PinGlyph")):0.###}, " +
                    $"shortcut center x={CenterX(Part(both, "AppShortcutLabel")):0.###}");
            }

            void CheckToggles(string layout)
            {
                var unmarked = (Row)empty.Content;
                var pinned = unmarked with { IsPinned = true };
                var flagged = unmarked with { Marker = "🚩" };
                var markedAndPinned = flagged with { IsPinned = true };
                foreach (var state in new[] { pinned, markedAndPinned, flagged, flagged with { Marker = "⭐" }, unmarked })
                {
                    empty.Content = state;
                    host.UpdateLayout();
                    CheckMarkerColumns($"{layout} toggle");
                    CheckIconColumn($"{layout} toggle");
                }
            }

            void CheckIconColumn(string layout)
            {
                var positions = rows.Children.Cast<ContentControl>()
                    .Select(row => (Row: (Row)row.Content, X: X(Part(row, "AppIcon"), rows))).ToArray();
                var expected = positions[0].X;
                var mismatch = string.Join(", ", positions.Select(p => $"{p.Row.FormattedTitle}={p.X}"));
                Require(positions.All(p => Math.Abs(p.X - expected) < 0.01),
                    $"{layout}: app icons must share one X coordinate; got {mismatch}.");
                Console.WriteLine($"PASS: {layout}: all {positions.Length} app icons at x={expected}");
            }

            void SaveOptions(bool left, string gap)
            {
                var options = new OptionsWindow();
                var position = (CheckBox)options.FindName("MarkersOnLeftCheckBox");
                var gapBox = (TextBox)options.FindName("MarkerIconGapBox");
                Require(position.IsChecked == (bool)settings[LeftSetting] &&
                    gapBox.Text == ((int)settings[GapSetting]).ToString(CultureInfo.CurrentCulture),
                    "Options reopens with the current marker settings.");
                position.IsChecked = left;
                gapBox.Text = gap;
                Require(gapBox.IsEnabled == left, "Gap is editable only for the left-side layout.");
                // Keep the standard Options warning about two disabled activation methods
                // out of this fixture only; the probe sends no input.
                ((CheckBox)options.FindName("AltTabCheckBox")).IsChecked = true;
                try { ((Button)options.FindName("Ok")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
                finally { settings["AltTabHook"] = false; }
            }

            void CheckSettingsFile(bool left, int gap)
            {
                var profile = XDocument.Load(settingsPath).Root.Element("localSettings")
                    .Element(Environment.MachineName.ToLowerInvariant());
                Require((bool)FindSetting(profile, LeftSetting) == left &&
                    (int)FindSetting(profile, GapSetting) == gap, "Saved marker settings do not match Options.");
            }

            void Capture(string name)
            {
                if (captureDirectory == null)
                    return;
                Directory.CreateDirectory(captureDirectory);
                var image = new RenderTargetBitmap((int)Math.Ceiling(rows.ActualWidth), (int)Math.Ceiling(rows.ActualHeight),
                    96, 96, PixelFormats.Pbgra32);
                rows.Background = (Brush)app.Resources["ControlBackgroundBrush"];
                host.UpdateLayout();
                image.Render(rows);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var stream = File.Create(Path.Combine(captureDirectory, name + ".png"));
                encoder.Save(stream);
            }
        }
        finally { app.Shutdown(); }
    }

    private static void WaitForIcons(Image[] icons)
    {
        bool Loaded() => icons.All(icon => icon.Source is BitmapSource { PixelWidth: > 0 });
        if (Loaded())
            return;
        var frame = new DispatcherFrame();
        var descriptor = DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));
        EventHandler changed = (_, _) => { if (Loaded()) frame.Continue = false; };
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timeout.Tick += (_, _) => frame.Continue = false;
        foreach (var icon in icons)
            descriptor.AddValueChanged(icon, changed);
        timeout.Start();
        try { Dispatcher.PushFrame(frame); }
        finally
        {
            timeout.Stop();
            foreach (var icon in icons)
                descriptor.RemoveValueChanged(icon, changed);
        }
        Require(Loaded(), "The owned fixture window's app icon did not render.");
    }

    private static XElement FindSetting(XElement profile, string key) =>
        profile.Elements("setting").Single(s => (string)s.Attribute("name") == key);

    private static double X(FrameworkElement part, FrameworkElement row) =>
        part.TranslatePoint(new Point(), row).X;

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    public sealed record Row(string FormattedTitle, string Marker, bool IsPinned, IntPtr HWnd, string ShortcutLabel = null)
    {
        public string FormattedProcessTitle => "Fixture";
        public bool IsBeingClosed => false;
        public Brush HighlightBackgroundBrush => Brushes.Transparent;
    }
}
