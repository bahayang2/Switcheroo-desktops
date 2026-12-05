/*
 * Switcheroo - The incremental-search task switcher for Windows.
 * https://github.com/coezbek/switcheroo
 * Copyright 2009, 2010 James Sulak
 * Copyright 2014 Regin Larsen
 * 
 * Switcheroo is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * Switcheroo is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with Switcheroo.  If not, see <http://www.gnu.org/licenses/>.
 */

using System;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Switcheroo.Properties;

namespace Switcheroo
{
    internal class Program
    {
        private const string mutex_id = "DBDE24E4-91F6-11DF-B495-C536DFD72085-switcheroo";

#if CONSOLE_DEBUG
        // P/Invoke declarations for console handling
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(uint dwProcessId);

        private const uint ATTACH_PARENT_PROCESS = 0xFFFFFFFF;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetConsoleCtrlHandler(ConsoleCtrlDelegate HandlerRoutine, bool Add);

        private delegate bool ConsoleCtrlDelegate(CtrlTypes CtrlType);

        private enum CtrlTypes
        {
            CTRL_C_EVENT = 0,
            CTRL_BREAK_EVENT = 1,
            CTRL_CLOSE_EVENT = 2,
            CTRL_LOGOFF_EVENT = 5,
            CTRL_SHUTDOWN_EVENT = 6
        }

        private static CancellationTokenSource _cts;
#endif

        public const string AppId = "github.com.coezbek.switcheroo";

        internal static string ExecutablePath
        {
            get
            {
                var path = System.Windows.Forms.Application.ExecutablePath;
                if (!Path.IsPathRooted(path) ||
                    !string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetFileName(path), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Start Switcheroo using its executable, not the .NET host.");
                return path;
            }
        }

        [DllImport("shell32.dll", SetLastError = true)]
        private static extern void SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string AppID);

        [STAThread]
        private static void Main()
        {
#if CONSOLE_DEBUG
            // Attach to the parent console (your WSL terminal)
            AttachConsole(ATTACH_PARENT_PROCESS);
            _cts = new CancellationTokenSource();
            
            // Set up the low-level handler
            SetConsoleCtrlHandler(type => {
                Console.WriteLine("Ctrl+C detected. Shutting down Switcheroo...");
                if (type == CtrlTypes.CTRL_C_EVENT)
                {
                    Console.WriteLine("Ctrl+C detected. Shutting down Switcheroo...");
                    _cts.Cancel();
                    // Return true to indicate we've handled the event
                    return true;
                }
                return false;
            }, true);
#endif
#if PORTABLE
            var portable = MakePortable(Settings.Default);
            // Recovery may load an older backup: don't use it to request elevation.
            if (portable.WriteBlockReason == null && TryRestartAsAdministrator())
                return;
#else
            InstalledSettingsMigration.TryMigrate(ExecutablePath);
            if (TryRestartAsAdministrator())
                return;
#endif

            // Start the elevated process before creating the mutex: UAC can launch it as another user.
            using (var mutex = new Mutex(false, mutex_id))
            {
                var hasHandle = false;
                try
                {
                    try
                    {
                        hasHandle = mutex.WaitOne(5000, false);
                        if (hasHandle == false) return; //another instance exist
                    }
                    catch (AbandonedMutexException)
                    {
                        hasHandle = true; // WaitOne grants ownership even when it reports abandonment.
                    }

                    MigrateUserSettings();

                    // Set the AppUserModelID for the process for proper taskbar grouping and toast notifications
                    SetCurrentProcessExplicitAppUserModelID(AppId);

                    var app = new App();
                    var mainWindow = new MainWindow();

#if CONSOLE_DEBUG
                    // When cancellation is requested, shut down the WPF application
                    _cts.Token.Register(() =>
                    {
                        // We need to dispatch this to the UI thread
                        app.Dispatcher.Invoke(app.Shutdown);
                    });
#endif

                    Console.WriteLine("Switcheroo started...");

                    // This starts the WPF message loop and blocks until the app exits
                    app.Run(mainWindow);
                }
                finally
                {
                    if (hasHandle)
                        mutex.ReleaseMutex();
                }
            }
        }

        private static bool TryRestartAsAdministrator()
        {
            if (!Settings.Default.RunAsAdmin || IsRunAsAdmin())
                return false;

            var executable = ExecutablePath;
            var startInfo = new ProcessStartInfo
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(executable),
                FileName = executable,
                Verb = "runas"
            };

            try
            {
                using (Process.Start(startInfo)) { }
                return true;
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED
            {
                return false; // Let the user open Options and turn off Run as Administrator.
            }
        }

        private static PortableSettingsProvider MakePortable(ApplicationSettingsBase settings)
        {
            var portableSettingsProvider = new PortableSettingsProvider(
                Path.ChangeExtension(ExecutablePath, ".settings"), Environment.MachineName);
            portableSettingsProvider.Initialize(null, null);
            var properties = settings.Properties;
            // Upgrade and Reset enumerate this collection, not just the properties' providers.
            settings.Providers.Clear();
            settings.Providers.Add(portableSettingsProvider);
            foreach (SettingsProperty prop in properties)
            {
                prop.Provider = portableSettingsProvider;
            }
            settings.Reload();
            return portableSettingsProvider;
        }

        private static void MigrateUserSettings()
        {
            if (!Settings.Default.FirstRun) return;
            var portable = Settings.Default.Properties[nameof(Settings.FirstRun)].Provider as PortableSettingsProvider;
            if (portable?.WriteBlockReason != null) return;

            Settings.Default.Upgrade();
            Settings.Default.FirstRun = false;
            Settings.Default.Save();
        }

        private static bool IsRunAsAdmin()
        {
            using var id = WindowsIdentity.GetCurrent();
            WindowsPrincipal principal = new WindowsPrincipal(id);

            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
    }
}
