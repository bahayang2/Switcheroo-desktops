using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using ManagedWinapi.Windows;
using Switcheroo.Core;

namespace Switcheroo
{
    public partial class MainWindow
    {
        private List<AppWindow> _sameAppWindows;

        private void SetUpSameAppHook()
        {
            _altTabHook.SameAppPressed += SameAppPressed;
            Closed += (_, _) => _altTabHook.Dispose();
        }

        private bool SameAppPressed(bool reverse)
        {
            // Leave the regular panel's column rotation and Alt assignments to WPF.
            if (IsVisible)
            {
                if (_sameAppWindows == null || !_altTabAutoSwitch || IsWindowActionOpen)
                    return false;

                var current = GetSelectedWindowHandle();
                int index = _unfilteredWindowList.FindIndex(row => row.HWnd == current);
                ClearAppShortcut();
                SelectSameAppWindow(index, reverse);
                return true;
            }

            var foreground = SystemWindow.ForegroundWindow;
            if (foreground == null || IsTaskView(foreground) ||
                new AppWindow(foreground.HWnd).ProcessId == Environment.ProcessId)
                return false;

            return BeginSameAppCycle(foreground, new WindowFinder().GetWindows(), reverse);
        }

        private bool BeginSameAppCycle(SystemWindow foreground, List<AppWindow> windows, bool reverse)
        {
            var source = windows.Find(window => window.HWnd == foreground.HWnd);
            if (source == null || AppShortcuts.GetAppKey(source) is not { } app)
                return false;

            // Keep one snapshot throughout the gesture. Desktop columns are a presentation
            // detail: the next selection follows global MRU, then native enumeration order.
            RememberForeground(source.HWnd);
            var matches = windows.Where(window => AppShortcuts.AppComparer.Equals(app, AppShortcuts.GetAppKey(window)))
                .OrderBy(window =>
                {
                    int rank = _recentForegroundWindows.IndexOf((window.HWnd, window.ProcessId));
                    return rank < 0 ? int.MaxValue : rank;
                }).ToList();
            if (matches.Count < 2)
                return false;
            if (matches.Count == 2)
            {
                matches[1].SwitchToLastVisibleActivePopup();
                return true;
            }

            _foregroundWindow = foreground;
            _sameAppWindows = matches;
            LoadData(InitialFocus.NextItem);
            SelectSameAppWindow(0, reverse);
            _openedByAltTab = _altTabAutoSwitch = true;
            tb.IsEnabled = false;
            ActivateAndFocusMainWindow();
            Keyboard.Focus(this);
            UpdateSearchPresentation();
            Opacity = 1;
            return true;
        }

        private void SelectSameAppWindow(int index, bool reverse)
        {
            int count = _unfilteredWindowList.Count;
            for (int step = 0; step < count; step++)
            {
                index = (index + count + (reverse ? -1 : 1)) % count;
                var row = _unfilteredWindowList[index];
                if (!row.IsOriginalWindowOpen)
                    continue;
                SelectSearchResult(row);
                return;
            }
            HideWindow();
        }
    }
}
