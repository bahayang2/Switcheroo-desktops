using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using ManagedWinapi.Windows;
using Switcheroo;
using Forms = System.Windows.Forms;
using static IconHoverProbe;

internal static class IconDragProbe
{
    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);

    internal static void ClickIcon(MainWindow panel)
    {
        var point = Forms.Cursor.Position;
        if (Forms.Control.MouseButtons != Forms.MouseButtons.None ||
            SystemWindow.FromPoint(point.X, point.Y)?.HWnd != Handle(panel) ||
            panel.InputHitTest(panel.PointFromScreen(new Point(point.X, point.Y))) is not System.Windows.Controls.Image { Name: "AppIcon" })
            throw new InvalidOperationException("Expected the panel icon before clicking.");
        mouse_event(2, 0, 0, 0, UIntPtr.Zero);
        mouse_event(4, 0, 0, 0, UIntPtr.Zero);
    }

    internal static int Run(string folder)
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var original = Forms.Cursor.Position;
        var file = Path.Combine(folder, "drag.txt");
        File.WriteAllText(file, "fixture");
        Theme.Apply();
        app.Dispatcher.InvokeAsync(async () =>
        {
            int exit = 0;
            try
            {
                var panel = new MainWindow();
                app.MainWindow = panel;
                foreach (var mode in new[] { "drop", "cancel", "reject" })
                {
                    var target = new Window { Title = "Hover destination " + mode,
                        Background = Brushes.White, WindowState = WindowState.Maximized, AllowDrop = mode != "reject" };
                    target.Show();
                    AppShortcutProbe.ActivateFixture(target, Handle(target));
                    await Drag(panel, target, file, mode);
                    target.Close();
                }
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); exit = 2; }
            finally { Forms.Cursor.Position = original; app.Shutdown(exit); }
        });
        return app.Run();
    }

    private static async Task Drag(MainWindow panel, Window target, string file, string mode)
    {
        var ready = new TaskCompletionSource<IntPtr>();
        var started = new TaskCompletionSource<bool>();
        var ended = new TaskCompletionSource<Forms.DragDropEffects>();
        bool releaseAtTarget = false;
        var thread = new Thread(() =>
        {
            var source = new Window { Title = "Hover source", Width = 320, Height = 200, Topmost = true,
                Left = 100, Top = 100, Background = Brushes.White };
            source.MouseLeftButtonDown += (_, _) =>
            {
                source.Topmost = false;
                var data = new Forms.DataObject();
                data.SetFileDropList(new() { file });
                using var control = new Forms.Control();
                control.QueryContinueDrag += (_, e) =>
                {
                    started.TrySetResult(true);
                    if ((e.KeyState & 1) == 0 && !Volatile.Read(ref releaseAtTarget))
                        e.Action = Forms.DragAction.Cancel;
                };
                ended.SetResult(control.DoDragDrop(data, Forms.DragDropEffects.Copy));
                source.Close();
                source.Dispatcher.InvokeShutdown();
            };
            source.Show();
            AppShortcutProbe.ActivateFixture(source, Handle(source));
            ready.SetResult(Handle(source));
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var sourceHandle = await ready.Task.WaitAsync(TimeSpan.FromSeconds(3));
        SystemWindow.ForegroundWindow = new SystemWindow(sourceHandle);
        int drops = 0;
        bool over = false;
        target.DragOver += (_, e) =>
        {
            over = e.GetPosition(target).X < 150;
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        };
        target.Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length == 1 &&
                paths[0] == file && e.GetPosition(target).X < 150) drops++;
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        };
        var bounds = new SystemWindow(sourceHandle).Rectangle;
        var start = new System.Drawing.Point(bounds.Left + 60, bounds.Top + 80);
        Forms.Cursor.Position = start;
        var readyClock = Stopwatch.StartNew();
        while (SystemWindow.FromPoint(start.X, start.Y)?.HWnd != sourceHandle && readyClock.ElapsedMilliseconds < 1500)
            await Task.Delay(20);
        Check(Forms.Control.MouseButtons == Forms.MouseButtons.None && Forms.Cursor.Position == start &&
            SystemWindow.FromPoint(start.X, start.Y)?.HWnd == sourceHandle, mode + ": owned drag source");
        mouse_event(2, 0, 0, 0, UIntPtr.Zero);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            ProbeProgram.ShowPanel(panel);
            AppShortcutProbe.ActivateFixture(panel, Handle(panel));
            panel.UpdateLayout();
            var icon = await Icon(panel, target);
            var clock = Stopwatch.StartNew();
            Forms.Cursor.Position = icon;
            while (panel.IsVisible && clock.ElapsedMilliseconds < 2000) await Task.Delay(20);
            Check(!panel.IsVisible && clock.ElapsedMilliseconds > 600 &&
                SystemWindow.ForegroundWindow.HWnd == Handle(target) && drops == 0 && !ended.Task.IsCompleted &&
                Forms.Control.MouseButtons == Forms.MouseButtons.Left, $"{mode}: drag still held after switch at {clock.ElapsedMilliseconds} ms");
            var destination = target.PointToScreen(new Point(80, 90));
            Forms.Cursor.Position = new((int)destination.X, (int)destination.Y);
            while (!over && mode != "reject" && clock.ElapsedMilliseconds < 3000) await Task.Delay(20);
            Check((mode == "reject" || over) && SystemWindow.FromPoint((int)destination.X, (int)destination.Y)?.HWnd ==
                Handle(target) && drops == 0, mode + ": moved to owned destination before release");
            Volatile.Write(ref releaseAtTarget, mode != "cancel");
        }
        finally { mouse_event(4, 0, 0, 0, UIntPtr.Zero); }
        var effect = await ended.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Check(drops == (mode == "drop" ? 1 : 0) && File.ReadAllText(file) == "fixture" &&
            effect == (mode == "drop" ? Forms.DragDropEffects.Copy : Forms.DragDropEffects.None),
            $"{mode}: drops={drops}, effect={effect}, original intact");
    }
}
