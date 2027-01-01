using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using ManagedWinapi.Windows;
using Switcheroo;
using Cursor = System.Windows.Forms.Cursor;
using Pixel = System.Drawing.Point;

internal static class IconHoverProbe
{
    internal static int Run()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var original = Cursor.Position;
        Theme.Apply();
        app.Dispatcher.InvokeAsync(async () =>
        {
            int exit = 0;
            try
            {
                var a = new Window { Title = "Hover fixture A", Width = 280, Height = 160 };
                var b = new Window { Title = "Hover fixture B", Width = 280, Height = 160 };
                a.Show();
                b.Show();
                var panel = new MainWindow();
                app.MainWindow = panel;
                ProbeProgram.ShowPanel(panel);
                AppShortcutProbe.ActivateFixture(panel, Handle(panel));
                Check(SystemWindow.ForegroundWindow.HWnd == Handle(panel), "panel starts in foreground");
                panel.UpdateLayout();
                var first = await Icon(panel, a);
                var second = await Icon(panel, b);
                Cursor.Position = new(first.X + 50, first.Y - 7);
                await Task.Delay(720);
                Check(panel.IsVisible, "title does not switch");
                Cursor.Position = new(first.X + 50, first.Y + 7);
                await Task.Delay(720);
                Check(panel.IsVisible, "app name does not switch");
                Cursor.Position = first;
                await Task.Delay(480);
                Cursor.Position = new(first.X - 17, first.Y);
                await Task.Delay(710);
                Check(panel.IsVisible, "leaving the icon before 600 ms cancels");
                for (int i = 0; i < 6; i++)
                {
                    Cursor.Position = i % 2 == 0 ? first : second;
                    await Task.Delay(120);
                }
                Check(panel.IsVisible, "rapid crossing does not switch");
                Cursor.Position = first;
                await Task.Delay(430);
                var clock = Stopwatch.StartNew();
                Cursor.Position = second;
                while (panel.IsVisible && clock.ElapsedMilliseconds < 1400)
                {
                    await Task.Delay(75);
                    if (panel.IsVisible)
                        Cursor.Position = new(second.X + (int)(clock.ElapsedMilliseconds / 75 % 5), second.Y);
                }
                long elapsed = clock.ElapsedMilliseconds;
                while (SystemWindow.ForegroundWindow.HWnd != Handle(b) && clock.ElapsedMilliseconds < 1600)
                    await Task.Delay(20);
                Check(!panel.IsVisible && elapsed is > 600 and < 1000 &&
                    SystemWindow.ForegroundWindow.HWnd == Handle(b),
                    $"new icon gets its own dwell despite small movements; hidden at {elapsed} ms, B foreground={SystemWindow.ForegroundWindow.HWnd == Handle(b)}");

                ProbeProgram.Settings["TwoColumnLayout"] = true;
                ProbeProgram.ShowPanel(panel);
                AppShortcutProbe.ActivateFixture(panel, Handle(panel));
                panel.UpdateLayout();
                first = await Icon(panel, a);
                Cursor.Position = first;
                await Task.Delay(410);
                ProbeProgram.LoadPanel(panel);
                await Task.Delay(750);
                Check(panel.IsVisible, "reload cancels dwell under stationary cursor");
                Cursor.Position = await Icon(panel, b);
                await Task.Delay(410);
                panel.Hide();
                await panel.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                panel.Show();
                panel.Opacity = 1;
                AppShortcutProbe.ActivateFixture(panel, Handle(panel));
                Check(panel.IsVisible, "panel reopened after deferred hide");
                await Task.Delay(750);
                Check(panel.IsVisible, "hide and reopen cancel dwell");
                Cursor.Position = await Icon(panel, a);
                await Task.Delay(400);
                a.Close();
                await Task.Delay(500);
                Check(panel.IsVisible, "closed target cannot switch");
                var dest = await Icon(panel, b);
                var from = Cursor.Position;
                Cursor.Position = dest;
                clock.Restart();
                while ((panel.IsVisible || SystemWindow.ForegroundWindow.HWnd != Handle(b)) && clock.ElapsedMilliseconds < 1600)
                    await Task.Delay(20);
                Check(!panel.IsVisible && SystemWindow.ForegroundWindow.HWnd == Handle(b),
                    $"two-column icon switch {from} to {dest}, visible={panel.IsVisible}, opacity={panel.Opacity}, active={b.IsActive}, {clock.ElapsedMilliseconds} ms");
                ProbeProgram.ShowPanel(panel);
                AppShortcutProbe.ActivateFixture(panel, Handle(panel));
                panel.UpdateLayout();
                Cursor.Position = await Icon(panel, b);
                await Task.Delay(160);
                IconDragProbe.ClickIcon(panel);
                await Task.Delay(780);
                Check(panel.IsVisible && ((TextBox)panel.FindName("tb")).Text.Contains("app:"),
                    "clicking the icon filters without a delayed switch");
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); exit = 2; }
            finally { Cursor.Position = original; app.Shutdown(exit); }
        });
        return app.Run();
    }

    internal static IntPtr Handle(Window window) => new WindowInteropHelper(window).Handle;

    internal static async Task<Pixel> Icon(MainWindow panel, Window target)
    {
        var icon = AppShortcutProbe.Visuals<Image>(panel).Single(image => image.IsVisible &&
            image.Name == "AppIcon" && image.DataContext is AppWindowViewModel row && row.HWnd == Handle(target));
        icon.BringIntoView();
        panel.UpdateLayout();
        var clock = Stopwatch.StartNew();
        while ((icon.Source == null || icon.ActualWidth == 0) && clock.ElapsedMilliseconds < 2000)
            await Task.Delay(20);
        var point = icon.PointToScreen(new Point(icon.ActualWidth / 2, icon.ActualHeight / 2));
        if (panel.InputHitTest(panel.PointFromScreen(point)) != icon)
            throw new InvalidOperationException($"Cannot hit {target.Title} icon at {point}: {panel.InputHitTest(panel.PointFromScreen(point))}");
        return new((int)point.X, (int)point.Y);
    }

    internal static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("FAIL: " + message);
        Console.WriteLine("PASS: " + message);
    }
}
