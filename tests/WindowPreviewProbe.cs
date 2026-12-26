using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Switcheroo;
using Switcheroo.Core;

internal static class WindowPreviewProbe
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static int Run()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var settings = ProbeProgram.Settings;
        var anonymous = TitleFormatter.Anonymize;
        try
        {
            Theme.Apply();
            Require((bool)settings["WindowPreviewEnabled"] && (int)settings["WindowPreviewDelay"] == 250,
                "Previews default to enabled with a 250 ms delay.");
            settings["WindowPreviewEnabled"] = false;
            var panel = new MainWindow { ShowActivated = false, IsHitTestVisible = false };
            app.MainWindow = panel;
            // PreloadData queues a hide at Input priority. Drain it before showing the fixture panel.
            panel.Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
            panel.Width = 360;
            panel.Height = 220;
            var first = Fixture("Preview fixture A - full title");
            var second = Fixture("Preview fixture B - full title");
            var a = new AppWindowViewModel(new AppWindow(new WindowInteropHelper(first).Handle));
            var b = new AppWindowViewModel(new AppWindow(new WindowInteropHelper(second).Handle));
            var type = typeof(MainWindow);
            var columns = (IList)type.GetField("_visibleListBoxes", Hidden).GetValue(panel);
            var list = new PerformanceListBox { ItemsSource = new[] { a, b } };
            columns.Clear();
            columns.Add(list);
            type.GetField("_activeColumnIndex", Hidden).SetValue(panel, 0);
            panel.Show();
            panel.UpdateLayout();
            void Select(AppWindowViewModel target)
            {
                list.SelectedItem = target;
                type.GetMethod("UpdateWindowPreview", Hidden).Invoke(panel, null);
            }
            Window Preview() => (Window)type.GetField("_preview", Hidden).GetValue(panel);
            IntPtr Thumbnail(Window window) => (IntPtr)window.GetType().GetField("_thumbnail", Hidden).GetValue(window);
            void TogglePreview()
            {
                var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(panel), 0, Key.F7)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                panel.RaiseEvent(key);
            }

            Select(a);
            TogglePreview();
            Require(type.GetField("_previewTarget", Hidden).GetValue(panel) == null, "Opt-out prevents scheduling.");
            settings["WindowPreviewEnabled"] = true;
            settings["WindowPreviewWidth"] = 240;
            TitleFormatter.Anonymize = false;
            Select(a);
            Select(b);
            Require(Preview() == null, "Rapid selection does not create an immediate preview.");
            Pump();
            var preview = Preview();
            Require(preview?.IsVisible == true && !preview.IsActive && !preview.ShowActivated &&
                !preview.ShowInTaskbar && preview.Width <= 240 && Thumbnail(preview) != IntPtr.Zero,
                "A non-activating DWM preview respects the configured width.");
            Require(Labels(preview).Contains(second.Title), "The settled fixture is previewed.");
            TogglePreview();
            Require(Preview() == null && !preview.IsVisible && Thumbnail(preview) == IntPtr.Zero &&
                (bool)settings["WindowPreviewEnabled"], "F7 releases only the current session preview.");
            Select(a);
            Pump();
            Require(Preview() == null, "F7 stays paused when selecting a different row.");
            TogglePreview();
            Pump();
            preview = Preview();
            Require(preview?.IsVisible == true && Labels(preview).Contains(first.Title), "F7 resumes the new selection.");
            TitleFormatter.Anonymize = true;
            type.GetMethod("UpdateWindowPreview", Hidden).Invoke(panel, null);
            TogglePreview();
            Require(Preview() == null && !preview.IsVisible && Thumbnail(preview) == IntPtr.Zero,
                "Anonymizing immediately releases a visible preview.");
            TitleFormatter.Anonymize = false;
            var transient = Fixture("Closing before preview");
            var closed = new AppWindowViewModel(new AppWindow(new WindowInteropHelper(transient).Handle));
            type.GetMethod("ScheduleWindowPreview", Hidden).Invoke(panel, new object[] { closed });
            transient.Close();
            Pump();
            Require(Preview() == null, "Closing a pending source prevents a stale preview.");
            Select(b);
            Pump();
            preview = Preview();
            Require(preview?.IsVisible == true && Thumbnail(preview) != IntPtr.Zero,
                "A valid selection resumes previews after cancellation.");
            first.WindowState = WindowState.Minimized;
            Select(a);
            Require(!preview.IsVisible && Thumbnail(preview) == IntPtr.Zero, "Retargeting releases the thumbnail.");
            Pump();
            var fallback = Preview();
            Require(fallback?.IsVisible == true && Thumbnail(fallback) == IntPtr.Zero &&
                Labels(fallback).Contains(first.Title) && Labels(fallback).Contains(a.ProcessTitle),
                "Minimized fixtures show the full title and process.");
            first.WindowState = WindowState.Normal;
            Pump();
            var restored = Preview();
            Require(restored == fallback && restored.IsVisible && !restored.IsActive && Thumbnail(restored) != IntPtr.Zero &&
                Labels(restored).Contains(first.Title) && list.SelectedItem == a,
                "Restoring the selected source resumes its live preview without reselection.");
            first.WindowState = WindowState.Minimized;
            Pump();
            var minimized = Preview();
            Require(minimized == restored && minimized.IsVisible && !minimized.IsActive && Thumbnail(minimized) == IntPtr.Zero &&
                Labels(minimized).Contains(first.Title) && list.SelectedItem == a,
                "Minimizing the selected source releases the live thumbnail and keeps its caption.");
            Select(b);
            TitleFormatter.Anonymize = true;
            Pump();
            Require(Preview() == null, "Anonymizing cancels pending previews.");
            TitleFormatter.Anonymize = false;
            second.Title = string.Concat(Enumerable.Repeat("文件 文件 工作報表 Quarterly report — ", 128));
            Select(b);
            Pump();
            var longPreview = Preview();
            var caption = ((StackPanel)longPreview.Content).Children.OfType<StackPanel>().Single()
                .Children.OfType<TextBlock>().Last();
            Require(Thumbnail(longPreview) != IntPtr.Zero && longPreview.Height <= 280,
                "A long title must leave space for its live thumbnail.");
            Require(caption.ActualHeight <= caption.LineHeight * 3 && caption.Text == second.Title,
                "Long captions keep the original text within three lines.");
            Console.WriteLine($"Preview width={longPreview.Width} height={longPreview.Height} titleHeight={caption.ActualHeight}");
            ProcessHighlightsProbe.SaveImage(longPreview,
                @"C:\Users\baha\AppData\Local\SwitcherooDesktopsBuild\tests\captures\after\preview-caption.png");
            Pump();
            Require(Preview() == longPreview && Thumbnail(longPreview) != IntPtr.Zero,
                "An unchanged source keeps its existing thumbnail.");
            second.Close();
            Pump();
            var timer = (DispatcherTimer)type.GetField("_previewDelay", Hidden).GetValue(panel);
            Require(Preview() == null && !longPreview.IsVisible && Thumbnail(longPreview) == IntPtr.Zero &&
                type.GetField("_previewTarget", Hidden).GetValue(panel) == null && !timer.IsEnabled,
                $"Closed source cleanup: visible={longPreview.IsVisible}, thumbnail={Thumbnail(longPreview)}, timer={timer.IsEnabled}");
            Select(a);
            Require(timer.IsEnabled, "A new selection still schedules a preview.");
            panel.Hide();
            Pump();
            Require(Preview() == null && !timer.IsEnabled, "Hiding the panel cancels pending previews.");
            panel.Show();
            Select(a);
            TogglePreview();
            Require(!timer.IsEnabled && Preview() == null, "F7 cancels the pending preview.");
            panel.Hide();
            panel.Show();
            Pump();
            Require(Preview()?.IsVisible == true && (bool)settings["WindowPreviewEnabled"],
                "Reopening the panel restores the configured preview preference.");
            return 0;
        }
        finally
        {
            TitleFormatter.Anonymize = anonymous;
            app.Shutdown();
        }
    }

    private static string[] Labels(Window preview) => ((StackPanel)preview.Content).Children
        .OfType<StackPanel>().Single().Children.OfType<TextBlock>().Select(label => label.Text).ToArray();

    private static Window Fixture(string title)
    {
        var window = new Window { Title = title, ShowActivated = false, Width = 360, Height = 180 };
        window.Show();
        return window;
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS: " + message);
    }
}
