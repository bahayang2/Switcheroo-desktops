using System;
using System.Collections.Specialized;
using System.Configuration;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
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

    internal static void LimitAltTab(AltTabHook hook, params IntPtr[] handles)
    {
        // Filter before suppression, not just in the queued UI event.
        Func<ManagedWinapi.Windows.SystemWindow, bool> ownsForeground =
            window => window.HWnd != IntPtr.Zero && Array.IndexOf(handles, window.HWnd) >= 0;
        typeof(AltTabHook).GetProperty("AcceptForeground", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(hook, ownsForeground);
    }

    internal static void WheelDown(UIElement target)
    {
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -360)
            { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        target.RaiseEvent(wheel);
        if (wheel.Handled) return;
        wheel.RoutedEvent = Mouse.MouseWheelEvent;
        target.RaiseEvent(wheel);
    }

    internal static void ShowPanel(MainWindow panel, bool activate = true)
    {
        LoadPanel(panel);
        panel.Show();
        panel.Opacity = 1;
        if (activate)
            panel.Activate();
    }

    internal static void LoadPanel(MainWindow panel)
    {
        // Drain the constructor's deferred Hide before loading an isolated panel.
        panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(MainWindow);
        var focus = type.GetNestedType("InitialFocus", BindingFlags.NonPublic);
        type.GetMethod("LoadData", hidden, null, new[] { focus }, null)
            .Invoke(panel, new[] { Enum.Parse(focus, "NextItem") });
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
                case ["search-ux", "--capture", var directory]:
                    return RunDesktop((_, _) => SearchUxProbe.Run(directory));
                case ["batch-actions"]:
                    return RunDesktop((_, _) => BatchActionsProbe.Run());
                case ["filter-controls"]:
                    return RunDesktop((_, _) => FilterControlsProbe.Run());
                case ["window-preview"]:
                    return RunDesktop((_, _) => WindowPreviewProbe.Run());
                case ["same-app"]:
                    return RunDesktop((_, _) => SameAppProbe.Run());
                case ["bring-here"]:
                    return RunDesktop((_, _) => BringHereProbe.Run());
                case ["monitor-filter"]:
                    return RunDesktop((_, _) => MonitorFilterProbe.Run());
                case ["saved-searches"]:
                    return RunDesktop((_, _) => SavedSearchProbe.Run());
                case ["saved-searches", var savedDirectory]:
                    return RunDesktop((_, _) => SavedSearchProbe.Run(savedDirectory));
                case ["close-confirmation"]:
                    return RunDesktop((_, _) => CloseConfirmationProbe.Run());
                case ["close-confirmation", var closeDirectory]:
                    return RunDesktop((_, _) => CloseConfirmationProbe.Run(closeDirectory));
                case ["panel", "--two-column"]:
                    return RunDesktop((_, path) => PanelBehaviorProbe.Run(path, false, twoColumn: true));
                case ["panel", "--benchmark"]:
                    return RunDesktop((_, path) => PanelBehaviorProbe.Run(path, true));
                case ["panel", "--benchmark-reopen"]:
                    return RunDesktop((_, _) => PanelReopenProbe.Run());
                case ["panel", "--benchmark-input"]:
                    return RunDesktop((_, _) => PanelReopenProbe.Run(typing: true));
                case ["panel", "--benchmark-highlight"]:
                    return RunDesktop((_, _) => PanelHighlightProbe.Run());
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
                case ["visual-capture", var theme, var scale, var directory]:
                    return RunDesktop((_, _) => VisualCaptureProbe.Run(theme, scale, directory));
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
                case ["app-shortcuts"]:
                    return RunDesktop((_, _) => AppShortcutProbe.Run());
                case ["app-shortcuts", "--plain-alt-tab"]:
                    return RunDesktop((_, _) => AppShortcutProbe.Run(plainAltTab: true));
                case ["app-shortcuts", "--caps-lock"]:
                    return RunDesktop((_, _) => AppShortcutProbe.Run(capsLock: true));
                case ["app-shortcut-fixture"]:
                    return AppShortcutProbe.RunFixture();
                case ["window-actions"]:
                    return RunDesktop((_, _) => WindowActionsProbe.Run());
                case ["icon-hover"]:
                    return RunDesktop((_, _) => IconHoverProbe.Run());
                case ["icon-drag"]:
                    return RunDesktop((folder, _) => IconDragProbe.Run(folder));
                case ["panel-regressions"]:
                    return RunDesktop((_, _) => PanelRegressionProbe.Run());
                case ["window-actions", "--quick-toggles"]:
                    return RunDesktop((_, _) => QuickToggleProbe.Run());
                case ["appearance-preview"]:
                    return RunDesktop((_, _) => AppearancePreviewProbe.Run());
                case ["desktops", "--move-window"]:
                    return RunDesktop((_, _) => DesktopParityProbe.RunMove());
                case ["alt-tab-callback"]:
                    return RunDesktop((_, _) => AltTabCallbackProbe.Run());
                case ["alt-tab-foreground"]:
                    return RunDesktop((_, _) => AltTabForegroundProbe.Run());
                case ["alt-tab-trace", var settingsPath]:
                    if (System.Diagnostics.Process.GetProcessesByName("switcheroo").Length != 0)
                    {
                        Console.Error.WriteLine("Exit the normal Switcheroo instance before starting this isolated trace.");
                        return 3;
                    }
                    return RunDesktop((_, _) => AltTabTraceProbe.Run(), settingsPath);
                case ["desktops"]:
                    return RunDesktop((_, _) => DesktopParityProbe.Run(true));
                case ["desktops", "--same-desktop"]:
                    return RunDesktop((_, _) => DesktopParityProbe.Run(false));
                default:
                    Console.Error.WriteLine("Usage: Switcheroo.Probes.exe settings [--verify-deployed <copied-settings>] | panel [--two-column | --benchmark | --benchmark-reopen | --benchmark-input | --capture <directory>] | panel-regressions | process-highlights [--capture <directory>] | marker-layout [--capture <directory>] | alt-held-pin | tray | startup-link | hook | app-shortcuts [--plain-alt-tab | --caps-lock] | window-actions [--quick-toggles] | appearance-preview | alt-tab-callback | alt-tab-foreground | alt-tab-trace <settings-path> | desktops [--same-desktop | --move-window]");
                    return 1;
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 2;
        }
    }

    private static int RunDesktop(Func<string, string, int> run, string settingsSource = null)
    {
        var folder = Directory.CreateTempSubdirectory("SwitcherooDesktopProbe-");
        try
        {
            var path = Path.Combine(folder.FullName, "probe.settings");
            if (settingsSource != null)
                File.Copy(settingsSource, path);
            var settings = Settings;
            var provider = NewProvider(path, Environment.MachineName);
            provider.Initialize(null, new NameValueCollection());
            settings.Providers.Add(provider);
            foreach (SettingsProperty property in settings.Properties)
                property.Provider = provider;
            settings.Reload();
            settings["EnableHotKey"] = false;
            if (settingsSource == null)
            {
                settings["AltTabHook"] = false;
                settings["PinnedProcesses"] = new StringCollection();
            }
            return run(folder.FullName, path);
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
