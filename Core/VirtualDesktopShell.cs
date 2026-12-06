using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Switcheroo.Core
{
    internal static class VirtualDesktopShell
    {
        private static readonly Guid ImmersiveShellClsid = new Guid("C2F03A33-21F5-47FA-B4BB-156362A2F239");
        private static readonly Guid DesktopManagerService = new Guid("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");

        internal static bool TryMoveWindow(IntPtr hWnd, Guid desktopId, out string failureReason)
        {
            var build = Environment.OSVersion.Version.Build;
            // shortcut: private COM slots vary even with the same IID; add builds only after checking their ABI.
            if (build != 26200 && build != 26300 && (build != 26100 ||
                Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR", 0) is not int revision || revision < 2605))
            {
                failureReason = $"Moving other apps' windows is unsupported on Windows build {build}. Use Task View (Win+Tab) instead.";
                return false;
            }

            var shell = (IShellServiceProvider)Activator.CreateInstance(Type.GetTypeFromCLSID(ImmersiveShellClsid, true));
            var managerIid = typeof(IVirtualDesktopManagerInternal).GUID;
            var manager = (IVirtualDesktopManagerInternal)shell.QueryService(DesktopManagerService, managerIid);
            var desktop = manager.FindDesktop(desktopId);
            if (desktop == null || desktop.GetId() != desktopId)
            {
                failureReason = "The destination desktop is no longer available. Refresh the desktop list and choose an existing desktop.";
                return false;
            }

            var viewsIid = typeof(IApplicationViewCollection).GUID;
            var views = (IApplicationViewCollection)shell.QueryService(viewsIid, viewsIid);
            var view = views.GetViewForHwnd(hWnd);
            if (view == null || !manager.CanViewMoveDesktops(view))
            {
                failureReason = "Windows does not allow this window to move between desktops. Check whether it is shown on all desktops in Task View (Win+Tab).";
                return false;
            }

            manager.MoveViewToDesktop(view, desktop);
            failureReason = null;
            return true;
        }

        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellServiceProvider
        {
            [return: MarshalAs(UnmanagedType.IUnknown)]
            object QueryService(in Guid service, in Guid interfaceId);
        }

        [ComImport, Guid("53F5CA0B-158F-4124-900C-057158060B27"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktopManagerInternal
        {
            void _VtblGap1_1();
            void MoveViewToDesktop(IApplicationView view, IVirtualDesktop desktop);
            [return: MarshalAs(UnmanagedType.Bool)]
            bool CanViewMoveDesktops(IApplicationView view);
            void _VtblGap2_8();
            IVirtualDesktop FindDesktop(in Guid desktopId);
        }

        [ComImport, Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IApplicationViewCollection
        {
            void _VtblGap1_3();
            IApplicationView GetViewForHwnd(IntPtr hWnd);
        }

        [ComImport, Guid("372E1D3B-38D3-42E4-A15B-8AB2B178F513"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IApplicationView { }

        [ComImport, Guid("3F07F4BE-B107-441A-AF0F-39D82529072C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktop
        {
            void _VtblGap1_1();
            Guid GetId();
        }
    }
}
