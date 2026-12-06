using System;
using System.Collections.Specialized;
using System.Configuration;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Switcheroo;

internal static class ProbeProgram
{
    internal static readonly Assembly AppAssembly = typeof(PortableSettingsProvider).Assembly;
    internal static ApplicationSettingsBase Settings => (ApplicationSettingsBase)AppAssembly
        .GetType("Switcheroo.Properties.Settings", true).GetProperty("Default").GetValue(null);

    internal static PortableSettingsProvider NewProvider(string path, string machine) =>
        (PortableSettingsProvider)Activator.CreateInstance(typeof(PortableSettingsProvider),
            BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { path, machine }, null);

    internal static void ShowPanel(MainWindow panel, bool activate = true)
    {
        // Drain the constructor's deferred Hide before loading an isolated panel.
        panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(MainWindow);
        var focus = type.GetNestedType("InitialFocus", BindingFlags.NonPublic);
        type.GetMethod("LoadData", hidden, null, new[] { focus }, null)
            .Invoke(panel, new[] { Enum.Parse(focus, "NextItem") });
        panel.Show();
        panel.Opacity = 1;
        if (activate)
            panel.Activate();
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            switch (args)
            {
                case ["settings"]:
                    return PortableSettingsProbe.Run([]);
                case ["settings", "--verify-deployed", var path]:
                    return PortableSettingsProbe.Run(["--verify-deployed", path]);
                case ["panel"]:
                    return RunDesktop((_, path) => PanelBehaviorProbe.Run(path, false));
                case ["panel", "--two-column"]:
                    return RunDesktop((_, path) => PanelBehaviorProbe.Run(path, false, twoColumn: true));
                case ["panel", "--benchmark"]:
                    return RunDesktop((_, path) => PanelBehaviorProbe.Run(path, true));
                case ["panel", "--capture", var directory]:
                    return RunDesktop((_, path) => PanelBehaviorProbe.Run(path, false, directory));
                case ["process-highlights"]:
                    return RunDesktop((_, _) => ProcessHighlightsProbe.Run(null));
                case ["process-highlights", "--capture", var directory]:
                    return RunDesktop((_, _) => ProcessHighlightsProbe.Run(directory));
                case ["marker-layout"]:
                    return RunDesktop((_, path) => MarkerLayoutProbe.Run(path, null));
                case ["marker-layout", "--capture", var directory]:
                    return RunDesktop((_, path) => MarkerLayoutProbe.Run(path, directory));
                case ["alt-held-pin"]:
                    return RunDesktop((folder, _) => AltHeldPinProbe.Run(folder));
                case ["tray"]:
                    return RunDesktop((_, _) => TrayProbe.Run());
                case ["startup-link"]:
                    return StartupLinkProbe.Run();
                case ["hook"]:
                    using (var hook = new AltTabHook())
                        Console.WriteLine("PASS: Windows registered the production Alt+Tab hook.");
                    return 0;
                case ["alt-tab-callback"]:
                    return RunDesktop((_, _) => AltTabCallbackProbe.Run());
                case ["alt-tab-foreground"]:
                    return RunDesktop((_, _) => AltTabForegroundProbe.Run());
                case ["desktops"]:
                    return RunDesktop((_, _) => DesktopParityProbe.Run(true));
                case ["desktops", "--same-desktop"]:
                    return RunDesktop((_, _) => DesktopParityProbe.Run(false));
                default:
                    Console.Error.WriteLine("Usage: Switcheroo.Probes.exe settings [--verify-deployed <copied-settings>] | panel [--two-column | --benchmark | --capture <directory>] | process-highlights [--capture <directory>] | marker-layout [--capture <directory>] | alt-held-pin | tray | startup-link | hook | alt-tab-callback | alt-tab-foreground | desktops [--same-desktop]");
                    return 1;
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 2;
        }
    }

    private static int RunDesktop(Func<string, string, int> run)
    {
        var folder = Directory.CreateTempSubdirectory("SwitcherooDesktopProbe-");
        try
        {
            var path = Path.Combine(folder.FullName, "probe.settings");
            var settings = Settings;
            var provider = NewProvider(path, Environment.MachineName);
            provider.Initialize(null, new NameValueCollection());
            settings.Providers.Add(provider);
            foreach (SettingsProperty property in settings.Properties)
                property.Provider = provider;
            settings.Reload();
            settings["EnableHotKey"] = false;
            settings["AltTabHook"] = false;
            settings["PinnedProcesses"] = new StringCollection();
            return run(folder.FullName, path);
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
