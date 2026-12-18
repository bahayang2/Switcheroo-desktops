using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Switcheroo.Core
{
    public class VirtualDesktopManager
    {
        private static readonly Guid VirtualDesktopManagerClsid = new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A");
        private const string VirtualDesktopsRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";

        private readonly IVirtualDesktopManager _virtualDesktopManager;

        public VirtualDesktopManager()
        {
            _virtualDesktopManager = CreateVirtualDesktopManager();
        }

        public IReadOnlyList<VirtualDesktop> GetDesktops()
        {
            var desktops = GetDesktopsFromRegistry();
            return desktops.Count > 0 ? desktops : new List<VirtualDesktop> { new VirtualDesktop(Guid.Empty, "Desktop 1") };
        }

        public Guid? GetWindowDesktopId(IntPtr hWnd)
        {
            if (_virtualDesktopManager == null || hWnd == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                Guid desktopId;
                _virtualDesktopManager.GetWindowDesktopId(hWnd, out desktopId);
                return desktopId;
            }
            catch (COMException)
            {
                return null;
            }
        }

        public Guid? GetCurrentDesktopId(IntPtr anchor)
        {
            // A panel left behind by a desktop switch is no longer a valid anchor.
            try
            {
                var id = GetWindowDesktopId(anchor);
                if (!id.HasValue || id == Guid.Empty)
                    return null;
                _virtualDesktopManager.IsWindowOnCurrentVirtualDesktop(anchor, out bool current);
                return current ? id : null;
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException or System.Security.SecurityException)
            {
                return null;
            }
        }

        public bool TryMoveWindowToDesktop(IntPtr hWnd, Guid desktopId, out string failureReason)
        {
            if (desktopId == Guid.Empty)
            {
                failureReason = "Select an existing virtual desktop in Task View (Win+Tab).";
                return false;
            }

            if (hWnd == IntPtr.Zero || WinApi.GetAncestor(hWnd, WinApi.GetAncestorFlags.GetRoot) != hWnd ||
                WinApi.GetWindowThreadProcessId(hWnd, out var processId) == 0)
            {
                failureReason = "The selected window is no longer available as a top-level window. Refresh the window list and try again.";
                return false;
            }

            if (_virtualDesktopManager == null)
            {
                failureReason = "Windows virtual desktop services are unavailable. Open Task View (Win+Tab) and try again.";
                return false;
            }

            try
            {
                if (processId == (uint)Environment.ProcessId)
                {
                    _virtualDesktopManager.MoveWindowToDesktop(hWnd, ref desktopId);
                }
                else if (!VirtualDesktopShell.TryMoveWindow(hWnd, desktopId, out failureReason))
                {
                    return false;
                }

                if (GetWindowDesktopId(hWnd) != desktopId)
                {
                    failureReason = "Windows did not confirm the move. Check the window in Task View (Win+Tab), including whether it is shown on all desktops.";
                    return false;
                }

                failureReason = null;
                return true;
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException or System.Security.SecurityException)
            {
                failureReason = ex.HResult switch
                {
                    unchecked((int)0x80070005) or unchecked((int)0x8013150A) =>
                        "Windows denied this move. Try moving the window from Task View (Win+Tab).",
                    unchecked((int)0x80070057) or unchecked((int)0x80070490) or unchecked((int)0x80070578) or unchecked((int)0x8002802B) =>
                        "Windows could not resolve the window or destination. Refresh the list or check the destination in Task View (Win+Tab).",
                    unchecked((int)0x80004002) or unchecked((int)0x80004001) or unchecked((int)0x80040154) =>
                        "This Windows build does not expose the required virtual desktop service. Use Task View (Win+Tab) instead.",
                    _ => $"Windows returned error 0x{ex.HResult:X8}. Check the window in Task View (Win+Tab)."
                };
                return false;
            }
        }

        private static IVirtualDesktopManager CreateVirtualDesktopManager()
        {
            try
            {
                var type = Type.GetTypeFromCLSID(VirtualDesktopManagerClsid);
                if (type == null)
                {
                    return null;
                }

                return (IVirtualDesktopManager)Activator.CreateInstance(type);
            }
            catch (COMException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static List<VirtualDesktop> GetDesktopsFromRegistry()
        {
            var desktops = new List<VirtualDesktop>();

            using (var key = Registry.CurrentUser.OpenSubKey(VirtualDesktopsRegistryPath, writable: false))
            {
                if (key == null)
                {
                    return desktops;
                }

                var virtualDesktopIds = key.GetValue("VirtualDesktopIDs") as byte[];
                if (virtualDesktopIds == null)
                {
                    return desktops;
                }

                const int guidSize = 16;
                var offset = 0;
                while (offset + guidSize <= virtualDesktopIds.Length)
                {
                    var desktopIdBytes = new byte[guidSize];
                    Array.Copy(virtualDesktopIds, offset, desktopIdBytes, 0, guidSize);
                    var desktopId = new Guid(desktopIdBytes);
                    desktops.Add(new VirtualDesktop(desktopId, GetDesktopName(key, desktopId, desktops.Count + 1)));
                    offset += guidSize;
                }
            }

            return desktops;
        }

        private static string GetDesktopName(RegistryKey virtualDesktopsKey, Guid desktopId, int fallbackIndex)
        {
            using (var desktopKey = virtualDesktopsKey.OpenSubKey(@"Desktops\" + desktopId.ToString("B"), writable: false))
            {
                var name = desktopKey?.GetValue("Name") as string;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return name;
                }
            }

            return "Desktop " + fallbackIndex;
        }
    }

    public class VirtualDesktop
    {
        public VirtualDesktop(Guid id, string name)
        {
            Id = id;
            Name = name;
        }

        public Guid Id { get; private set; }

        public string Name { get; private set; }
    }

    [ComImport]
    [Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IVirtualDesktopManager
    {
        void IsWindowOnCurrentVirtualDesktop(IntPtr topLevelWindow, [MarshalAs(UnmanagedType.Bool)] out bool isCurrentDesktop);

        void GetWindowDesktopId(IntPtr topLevelWindow, out Guid desktopId);

        void MoveWindowToDesktop(IntPtr topLevelWindow, ref Guid desktopId);
    }
}
