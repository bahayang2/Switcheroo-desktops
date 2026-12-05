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
using System.IO;
using System.Runtime.InteropServices;

namespace Switcheroo
{
    // Create a shortcut file in the current users start up folder
    // Based on this answer on Stackoverflow:
    // http://stackoverflow.com/a/19914018/198065
    public class AutoStart
    {
        public bool IsEnabled
        {
            get { return HasShortcut(); }

            set
            {
                try
                {
                    var appLink = GetAppLinkPath();
                    if (value)
                        CreateShortcut(appLink);
                    else
                        File.Delete(appLink);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[ERROR] Exception updating auto-start: {ex.Message}");
                    throw new AutoStartException(value
                        ? "It was not possible to create the shortcut to Switcheroo in the startup folder"
                        : "It was not possible to delete the shortcut to Switcheroo in the startup folder");
                }
            }
        }

        private static bool HasShortcut()
        {
            try
            {
                return File.Exists(GetAppLinkPath());
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERROR] Exception checking if auto-start is enabled: {ex.Message}");
                return false;
            }
        }

        private static string GetAppLinkPath()
        {
            var startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup,
                Environment.SpecialFolderOption.DoNotVerify);
            if (!Path.IsPathRooted(startup))
                throw new IOException("Windows did not provide a startup folder.");
            return Path.Combine(startup, "Switcheroo.lnk");
        }

        private static void CreateShortcut(string appLink)
        {
            var executable = Program.ExecutablePath;
            Directory.CreateDirectory(Path.GetDirectoryName(appLink));

            // Windows Script Host Shell Object
            var t = Type.GetTypeFromCLSID(new Guid("72C24DD5-D70A-438B-8A42-98424B88AFB8"));
            dynamic shell = Activator.CreateInstance(t);
            try
            {
                var lnk = shell.CreateShortcut(appLink);
                try
                {
                    lnk.TargetPath = executable;
                    lnk.WorkingDirectory = Path.GetDirectoryName(executable);
                    lnk.Save();
                }
                finally
                {
                    Marshal.FinalReleaseComObject(lnk);
                }
            }
            finally
            {
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }

    public class AutoStartException : Exception
    {
        public AutoStartException(string message)
            : base(message)
        {
        }
    }
}
