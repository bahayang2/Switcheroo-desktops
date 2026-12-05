using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Switcheroo;

internal static class StartupLinkProbe
{
    internal static int Run()
    {
        var expectedTarget = Environment.ProcessPath;
        if (!string.Equals(Path.GetFileName(expectedTarget), "Switcheroo.Probes.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Run startup-link using the Switcheroo.Probes.exe apphost.");

        var folder = Directory.CreateTempSubdirectory("SwitcherooStartupProbe-");
        try
        {
            var path = Path.Combine(folder.FullName, "Switcheroo.lnk");
            typeof(AutoStart).GetMethod("CreateShortcut", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, BindingFlags.DoNotWrapExceptions, null, new object[] { path }, null);
            if (!File.Exists(path))
                throw new InvalidOperationException("CreateShortcut did not save a .lnk file.");

            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            try
            {
                dynamic link = shell.CreateShortcut(path);
                try
                {
                    if (!string.Equals((string)link.TargetPath, expectedTarget, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("The startup shortcut does not target the running apphost.");
                    if (!string.Equals((string)link.WorkingDirectory, Path.GetDirectoryName(expectedTarget),
                            StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("The startup shortcut working directory is not the apphost directory.");
                }
                finally
                {
                    Marshal.FinalReleaseComObject(link);
                }
            }
            finally
            {
                Marshal.FinalReleaseComObject(shell);
            }
        }
        finally
        {
            folder.Delete(true);
        }

        Console.WriteLine("PASS: startup shortcut targets the running probe apphost and its directory.");
        return 0;
    }
}
