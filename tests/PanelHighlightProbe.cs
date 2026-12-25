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
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Switcheroo;
using Switcheroo.Core;
using Forms = System.Windows.Forms;

internal static class PanelHighlightProbe
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const int RowCount = 8, Width = 760, Height = 330, Warmup = 12, Samples = 48;

    internal static int Run()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var settings = ProbeProgram.Settings;
        settings["Theme"] = "Light";
        settings["GroupAppWindows"] = false;
        settings["TwoColumnLayout"] = false;
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var fixtures = new List<Window>();
        MainWindow panel = null;
        try
        {
            Theme.Apply();
            panel = new MainWindow();
            Drain(panel);
            ((Forms.NotifyIcon)Field("_notifyIcon").GetValue(panel)).Visible = false;
            var icon = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "icon.ico")));
            icon.Freeze();
            var desktop = new VirtualDesktop(new Guid("2ac19c66-4f90-4bc4-9231-000000000001"), "Highlight fixture");
            var ids = (Dictionary<IntPtr, Guid?>)Field("_searchDesktopIds").GetValue(panel);
            ids.Clear();
            var rows = new List<AppWindowViewModel>();
            for (int i = 0; i < RowCount; i++)
            {
                var title = $"Fixture {i + 1:00} - Project notes";
                var fixture = new Window { Title = title, ShowInTaskbar = false, ShowActivated = false };
                fixtures.Add(fixture);
                IntPtr handle = new WindowInteropHelper(fixture).EnsureHandle();
                ids[handle] = desktop.Id;
                MemoryCache.Default.Set($"IconImage-{handle}-{Environment.ProcessId}-longCache", icon, DateTimeOffset.MaxValue);
                rows.Add(new AppWindowViewModel(new AppWindow(handle))
                    { FormattedTitle = title, FormattedProcessTitle = "fixture" });
            }
            Field("_unfilteredWindowList").SetValue(panel, rows);
            Field("_foregroundWindow").SetValue(panel, null);
            typeof(MainWindow).GetMethod("RebuildDesktopColumns", Hidden).Invoke(panel, new object[] { new[] { desktop } });
            var column = ((IEnumerable)Field("_desktopColumns").GetValue(panel)).Cast<object>().Single();
            column.GetType().GetProperty("DisplayOrder").SetValue(column, rows);
            var target = (IList)column.GetType().GetProperty("Windows").GetValue(column);
            foreach (var row in rows)
                target.Add(row);
            var list = (ListBox)column.GetType().GetProperty("ListBox").GetValue(column);

            panel.Width = Width;
            panel.Height = Height;
            panel.ShowActivated = false;
            panel.Topmost = false;
            panel.Opacity = 1;
            panel.Show();
            Drain(panel);
            Require(panel.IsVisible && list.Items.Cast<object>().SequenceEqual(rows), "Owned fixture is not visible.");
            Require(panel.ActualWidth == Width && panel.ActualHeight == Height, "Unexpected fixture size.");
            Require(panel.Effect is null or DropShadowEffect, "Unexpected default Window effect.");
            bool nativeShadow = panel.Effect != null;
            var shadow = panel.Effect as DropShadowEffect ?? new DropShadowEffect
            {
                Color = panel.TryFindResource(SystemColors.WindowFrameColorKey) is Color color ? color : SystemColors.WindowFrameColor,
                BlurRadius = 8,
                Opacity = 0.24,
                ShadowDepth = 0
            };
            var dpi = VisualTreeHelper.GetDpi(panel);
            int width = (int)Math.Ceiling(Width * dpi.DpiScaleX);
            int height = (int)Math.Ceiling(Height * dpi.DpiScaleY);
            var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            var pixels = new byte[width * height * 4];
            var sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(ProbeProgram.AppAssembly.Location)));
            Console.WriteLine($"fixture=selection-only session={Process.GetCurrentProcess().SessionId} rows={RowCount} dip={Width}x{Height} px={width}x{height} dpi={dpi.PixelsPerInchX} wpf_tier={RenderCapability.Tier >> 16} app_sha256={sha}");
            string Label(bool effect) => effect
                ? (nativeShadow ? "native-shadow" : "injected-redesign-shadow")
                : (nativeShadow ? "cleared-shadow" : "native-none");
            Console.WriteLine($"shadow={Label(true)} none={Label(false)} color={shadow.Color} blur={shadow.BlurRadius} opacity={shadow.Opacity} depth={shadow.ShadowDepth}");

            // Prove that the forced-render target sees both a selection change and the
            // window-level effect; rendering panel.Content instead would omit that effect.
            panel.Effect = shadow;
            var onA = Capture(1);
            var onB = Capture(2);
            VerifyHover(Label(true));
            panel.Effect = null;
            var offA = Capture(1);
            var offB = Capture(2);
            VerifyHover(Label(false));
            Require(onA != onB && offA != offB && onA != offA && onB != offB,
                "Forced-render pixels do not distinguish both selections and both effect settings.");
            Console.WriteLine($"pixel_sha256 default_a={onA} default_b={onB} cleared_a={offA} cleared_b={offB}");

            var order = new[] { true, false, false, true, false, true, true, false };
            var measurements = new List<(bool Effect, double Total, double Render)>();
            for (int block = 0; block < order.Length; block++)
            {
                bool effect = order[block];
                panel.Effect = effect ? shadow : null;
                list.SelectedIndex = 2;
                Drain(panel);
                for (int i = -Warmup; i < Samples; i++)
                {
                    int next = 1 + ((i + Warmup) & 1);
                    long begin = Stopwatch.GetTimestamp();
                    list.SelectedIndex = next;
                    Drain(panel);
                    long renderStart = Stopwatch.GetTimestamp();
                    Render();
                    long end = Stopwatch.GetTimestamp();
                    var selected = list.ItemContainerGenerator.ContainerFromIndex(next) as ListBoxItem;
                    Require(panel.IsVisible && selected?.IsSelected == true && selected.ActualHeight > 0 &&
                        selected.TranslatePoint(new Point(0, selected.ActualHeight), panel).Y <= Height,
                        "Selection is not on a visible fixture row.");
                    if (i >= 0)
                        measurements.Add((effect, Elapsed(begin, end), Elapsed(renderStart, end)));
                }
                var chunk = measurements.Skip(block * Samples).Take(Samples);
                Console.WriteLine($"block={block + 1} effect={Label(effect)} n={Samples} " +
                    Summarize("total", chunk.Select(row => row.Total)) + " " +
                    Summarize("render", chunk.Select(row => row.Render)));
            }
            foreach (bool effect in new[] { true, false })
            {
                var group = measurements.Where(row => row.Effect == effect).ToArray();
                Console.WriteLine($"bench effect={Label(effect)} n={group.Length} " +
                    Summarize("total", group.Select(row => row.Total)) + " " +
                    Summarize("render", group.Select(row => row.Render)));
            }
            return 0;

            void Render()
            {
                bitmap.Clear();
                bitmap.Render(panel);
                bitmap.CopyPixels(pixels, width * 4, 0);
            }

            string Capture(int index)
            {
                list.SelectedIndex = index;
                Drain(panel);
                Render();
                Require(pixels.Any(b => b != 0), "Forced render is blank.");
                return Convert.ToHexString(SHA256.HashData(pixels));
            }

            void VerifyHover(string condition)
            {
                var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(3);
                var key = typeof(UIElement).GetFields(BindingFlags.Static | BindingFlags.NonPublic)
                    .Where(field => field.FieldType == typeof(DependencyPropertyKey))
                    .Select(field => (DependencyPropertyKey)field.GetValue(null))
                    .SingleOrDefault(value => value?.DependencyProperty == UIElement.IsMouseOverProperty);
                if (key == null)
                {
                    Console.WriteLine($"hover_simulated effect={condition} status=unavailable-key");
                    return;
                }
                Require(!item.IsSelected && !item.IsMouseOver, "Hover fixture must be an unselected and unhovered owned row.");
                var border = (Border)item.Template.FindName("Bd", item);
                var restingBrush = border.Background;
                var before = Capture(2);
                try
                {
                    item.SetValue(key, true);
                    var hovered = Capture(2);
                    // The CLR getter reads the input system's separate cache. Only the
                    // dependency property consumed by the template trigger is simulated.
                    bool state = (bool)item.GetValue(UIElement.IsMouseOverProperty);
                    bool brushChanged = !ReferenceEquals(restingBrush, border.Background);
                    Require(state && brushChanged && before != hovered,
                        $"Simulated owned-row hover not verified: dp={state} brush_changed={brushChanged} pixels_changed={before != hovered}.");
                    Console.WriteLine($"hover_simulated effect={condition} status=verified");
                }
                finally
                {
                    item.ClearValue(key);
                    Drain(panel);
                }
            }
        }
        finally
        {
            panel?.Hide();
            foreach (var fixture in fixtures)
                fixture.Close();
            app.Shutdown();
        }
    }

    private static FieldInfo Field(string name) => typeof(MainWindow).GetField(name, Hidden);
    private static double Elapsed(long begin, long end) => (end - begin) * 1000.0 / Stopwatch.Frequency;

    private static string Summarize(string metric, IEnumerable<double> values)
    {
        var sorted = values.OrderBy(value => value).ToArray();
        double Rank(double p) => sorted[(int)Math.Ceiling(p * sorted.Length) - 1];
        return $"{metric}_p50_ms={Rank(0.50):F3} {metric}_p95_ms={Rank(0.95):F3} {metric}_p99_ms={Rank(0.99):F3}";
    }

    private static void Drain(FrameworkElement root)
    {
        root.UpdateLayout();
        root.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        root.UpdateLayout();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
