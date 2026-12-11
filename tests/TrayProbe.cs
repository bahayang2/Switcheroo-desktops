using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Switcheroo;
using Forms = System.Windows.Forms;

internal static class TrayProbe
{
    internal static int Run()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var panel = new MainWindow();
        // Program.Main constructs the switcher before App.OnStartup loads the theme.
        Theme.Apply();
        app.MainWindow = panel;
        var tray = (Forms.NotifyIcon)typeof(MainWindow).GetField("_notifyIcon", BindingFlags.Instance | BindingFlags.NonPublic)
            .GetValue(panel);
        var menu = tray.ContextMenuStrip;
        if (!tray.Visible || menu == null)
            throw new InvalidOperationException("The probe's registered tray icon or its context menu is missing.");

        Forms.ToolStripMenuItem Command(string label)
        {
            var command = menu.Items.OfType<Forms.ToolStripMenuItem>()
                .Single(item => item.Text.Replace("&", "") == label);
            if (!command.Enabled || !command.Available)
                throw new InvalidOperationException("The tray command is unavailable: " + label);
            return command;
        }

        foreach (var label in new[] { "Options", "About" })
        {
            var command = Command(label);
            bool opened = false;
            app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                var dialog = app.Windows.Cast<Window>().SingleOrDefault(w =>
                    w.GetType().Name == label + "Window" && w.IsVisible);
                if (dialog != null)
                {
                    opened = true;
                    dialog.Close(); // Close only the dialog created in this probe process.
                }
            }));
            command.PerformClick();
            if (!opened)
                throw new InvalidOperationException("The tray command did not open its dialog: " + label);
            Console.WriteLine("PASS: tray " + label + " opens its dialog.");
        }

        var exit = Command("Exit");
        bool exited = false;
        app.Exit += (_, _) => exited = true;
        app.Dispatcher.BeginInvoke(new Action(exit.PerformClick));
        int result = app.Run();
        if (!exited || result != 0)
            throw new InvalidOperationException("Tray Exit did not shut down the probe cleanly.");
        Console.WriteLine("PASS: tray Exit shuts down the probe.");
        return 0;
    }
}
