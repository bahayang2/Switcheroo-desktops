using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ManagedWinapi.Accessibility;
using ManagedWinapi.Windows;
using Switcheroo.Core;
using Switcheroo.Properties;
using Forms = System.Windows.Forms;

namespace Switcheroo
{
    public partial class MainWindow
    {
        private const uint AltTabDiagnosticRootOwner = 3;
        private AltTabDiagnosticCapture _altTabDiagnostic;
        private string _altTabDiagnosticReport;

        private sealed class AltTabDiagnosticCapture
        {
            private const int EventLimit = 64;
            private readonly Stopwatch _clock = Stopwatch.StartNew();
            internal readonly List<string> Events = new(EventLimit);
            internal readonly DispatcherTimer Timer = new(DispatcherPriority.Background);
            internal bool GestureSeen, Accepted, NativeRelease, WpfRelease;
            internal bool TargetObserved, TargetForegroundEvent, TargetLost;
            internal int ActivationRequests, AttemptTick;
            // Handles are used only for comparisons during the capture and never enter the report.
            internal IntPtr Source, LastSelection, Target, TargetRoot;

            internal bool ReleaseObserved => NativeRelease || WpfRelease;

            internal void Record(string detail)
            {
                if (Events.Count < EventLimit - 1)
                    Events.Add($"{_clock.ElapsedMilliseconds,5} ms  {detail}");
                else if (Events.Count < EventLimit)
                    Events.Add("Event limit reached; summary still includes later observations.");
            }

            internal void Wait(TimeSpan interval)
            {
                Timer.Stop();
                Timer.Interval = interval;
                Timer.Start();
            }
        }

        private enum AltTabForegroundRole { None, Panel, Target, TargetOwnerGroup, Source, Other }

        private Forms.ToolStripMenuItem CreateAltTabDiagnosticMenuItem()
        {
            var item = new Forms.ToolStripMenuItem();
            var capture = new Forms.ToolStripMenuItem();
            capture.Click += AltTabDiagnosticClicked;
            var copy = new Forms.ToolStripMenuItem();
            copy.Click += (_, _) => CopyAltTabDiagnostic();
            item.DropDownItems.AddRange(new Forms.ToolStripItem[] { capture, copy });
            void UpdateDiagnosticMenu(object sender, EventArgs args)
            {
                item.Text = UiStrings.Get("Alt+Tab &diagnostic");
                capture.Text = UiStrings.Get(_altTabDiagnostic == null ? "Capture next Alt+Tab" : "Stop capture");
                copy.Text = UiStrings.Get("Copy diagnostic report");
                copy.Enabled = _altTabDiagnosticReport != null;
            }
            UpdateDiagnosticMenu(null, EventArgs.Empty);
            item.DropDownOpening += UpdateDiagnosticMenu;
            UiStrings.Changed += UpdateDiagnosticMenu;
            item.Disposed += (_, _) => UiStrings.Changed -= UpdateDiagnosticMenu;
            Closed += (_, _) =>
            {
                FinishAltTabDiagnostic(null);
                _altTabDiagnosticReport = null;
            };
            return item;
        }

        private void AltTabDiagnosticClicked(object sender, EventArgs e)
        {
            if (_altTabDiagnostic != null)
            {
                FinishAltTabDiagnostic("Stopped from tray");
                return;
            }

            _altTabDiagnosticReport = null;
            var capture = _altTabDiagnostic = new AltTabDiagnosticCapture();
            capture.Record($"Armed: Alt+Tab hook enabled={Settings.Default.AltTabHook}, auto-switch setting={Settings.Default.AutoSwitch}");
            capture.Timer.Tick += (_, _) => FinishAltTabDiagnostic(capture.ReleaseObserved ? "Release observation ended" : "Timed out");
            _altTabHook.Pressed += AltTabDiagnosticPressed;
            _altTabHook.Released += AltTabDiagnosticNativeRelease;
            IsVisibleChanged += AltTabDiagnosticVisibilityChanged;
            Activated += AltTabDiagnosticPanelActivationChanged;
            Deactivated += AltTabDiagnosticPanelActivationChanged;
            capture.Wait(TimeSpan.FromSeconds(30));
        }

        private void AltTabDiagnosticAccept(AltTabHookEventArgs e)
        {
            if (_altTabDiagnostic is not { } capture)
                return;
            if (capture.ReleaseObserved || (capture.Accepted && !IsVisible && !_openedByAltTab))
            {
                FinishAltTabDiagnostic("Next Alt+Tab started");
                return;
            }
            BeginAltTabDiagnosticGesture(capture);
            capture.Accepted = true;
            capture.Record($"Tab accepted: Ctrl={e.CtrlDown}, Shift={e.ShiftDown}, CapsLock={e.CapsLockOn}, panel visible={IsVisible}");
        }

        private static IntPtr CurrentAltTabDiagnosticForeground() => SystemWindow.ForegroundWindow.HWnd;

        private static bool IsAltTabDiagnosticTarget(AltTabForegroundRole role) =>
            role is AltTabForegroundRole.Target or AltTabForegroundRole.TargetOwnerGroup;

        private void BeginAltTabDiagnosticGesture(AltTabDiagnosticCapture capture)
        {
            if (capture.GestureSeen)
                return;
            capture.GestureSeen = true;
            capture.Source = CurrentAltTabDiagnosticForeground();
            capture.Wait(TimeSpan.FromSeconds(12));
        }

        private void AltTabDiagnosticPressed(object sender, AltTabHookEventArgs e)
        {
            if (_altTabDiagnostic is not { ReleaseObserved: false } capture)
                return;
            BeginAltTabDiagnosticGesture(capture);
            if (!e.Handled)
            {
                capture.Record("Tab not accepted by Switcheroo");
                return;
            }
            capture.LastSelection = GetSelectedWindowHandle();
            capture.Record($"Tab selection: present={capture.LastSelection != IntPtr.Zero}, " +
                $"panel active={IsActive}, keyboard focus within panel={IsKeyboardFocusWithin}, auto-switch={_altTabAutoSwitch}");
        }

        private void AltTabDiagnosticNativeRelease(bool ctrlDown)
        {
            if (_altTabDiagnostic is not { GestureSeen: true, NativeRelease: false } capture)
                return;
            if (!capture.ReleaseObserved)
                capture.Wait(TimeSpan.FromMilliseconds(450));
            capture.NativeRelease = true;
            var selected = _openedByAltTab && IsVisible ? GetSelectedWindowHandle() : IntPtr.Zero;
            capture.Record($"Native Left Alt release: Ctrl={ctrlDown}, auto-switch={_altTabAutoSwitch}, " +
                $"selection present={selected != IntPtr.Zero}, same as last Tab={selected != IntPtr.Zero && selected == capture.LastSelection}, " +
                $"foreground={AltTabDiagnosticRole(capture, CurrentAltTabDiagnosticForeground())}");
        }

        private void AltTabDiagnosticWpfRelease(bool alreadyHandled)
        {
            if (_altTabDiagnostic is not { GestureSeen: true, WpfRelease: false } capture)
                return;
            if (!capture.ReleaseObserved)
                capture.Wait(TimeSpan.FromMilliseconds(450));
            capture.WpfRelease = true;
            capture.Record($"WPF Left Alt preview release: already handled={alreadyHandled}");
        }

        private void AltTabDiagnosticSubmission(bool ctrlDown, bool fromWpf)
        {
            if (_altTabDiagnostic is { Accepted: true } capture)
                capture.Record($"Release handler entered: route={(fromWpf ? "WPF" : "native fallback")}, Ctrl={ctrlDown}, " +
                    $"eligible={!IsWindowActionOpen && (_shortcutAttempted || (_altTabAutoSwitch && !ctrlDown))}");
        }

        private void AltTabDiagnosticActivate(AppWindow window, bool fromAltRelease)
        {
            if (!fromAltRelease || _altTabDiagnostic is not { Accepted: true, ReleaseObserved: true } capture)
            {
                window.SwitchToLastVisibleActivePopup();
                return;
            }

            capture.Target = window.HWnd;
            capture.TargetRoot = AltTabDiagnosticGetAncestor(capture.Target, AltTabDiagnosticRootOwner);
            capture.ActivationRequests++;
            capture.TargetObserved = capture.TargetForegroundEvent = capture.TargetLost = false;
            capture.Record($"Activation requested: before={AltTabDiagnosticRole(capture, CurrentAltTabDiagnosticForeground())}, " +
                $"target is source={capture.Target == capture.Source}");
            capture.AttemptTick = Environment.TickCount;
            window.SwitchToLastVisibleActivePopup();
            var role = AltTabDiagnosticRole(capture, CurrentAltTabDiagnosticForeground());
            capture.TargetObserved |= IsAltTabDiagnosticTarget(role);
            capture.Record($"Activation call returned: foreground={role}");
        }

        private AltTabForegroundRole AltTabDiagnosticRole(AltTabDiagnosticCapture capture, IntPtr handle)
        {
            if (handle == IntPtr.Zero)
                return AltTabForegroundRole.None;
            if (handle == new WindowInteropHelper(this).Handle)
                return AltTabForegroundRole.Panel;
            if (handle == capture.Target)
                return AltTabForegroundRole.Target;
            // shortcut: match the owner group, use the actual activation HWND if exact popup identity is needed.
            if (capture.TargetRoot != IntPtr.Zero && AltTabDiagnosticGetAncestor(handle, AltTabDiagnosticRootOwner) == capture.TargetRoot)
                return AltTabForegroundRole.TargetOwnerGroup;
            return handle == capture.Source ? AltTabForegroundRole.Source : AltTabForegroundRole.Other;
        }

        private void AltTabDiagnosticForeground(AccessibleEventArgs e)
        {
            if (_altTabDiagnostic is not { ActivationRequests: > 0 } capture ||
                unchecked((int)(e.Time - (uint)capture.AttemptTick)) < 0)
                return;
            var role = AltTabDiagnosticRole(capture, e.HWnd);
            var isTarget = IsAltTabDiagnosticTarget(role);
            capture.TargetLost |= capture.TargetForegroundEvent && !isTarget;
            capture.TargetForegroundEvent |= isTarget;
            capture.TargetObserved |= isTarget;
            capture.Record($"Foreground event: {role}");
        }

        private void AltTabDiagnosticVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_altTabDiagnostic is { Accepted: true } capture)
                capture.Record(IsVisible ? "Panel shown" : "Panel hidden");
        }

        private void AltTabDiagnosticPanelActivationChanged(object sender, EventArgs e)
        {
            if (_altTabDiagnostic is { Accepted: true } capture)
                capture.Record(IsActive ? "Panel activated" : "Panel deactivated");
        }

        private void FinishAltTabDiagnostic(string reason)
        {
            if (_altTabDiagnostic is not { } capture)
                return;
            _altTabDiagnostic = null;
            capture.Timer.Stop();
            _altTabHook.Pressed -= AltTabDiagnosticPressed;
            _altTabHook.Released -= AltTabDiagnosticNativeRelease;
            IsVisibleChanged -= AltTabDiagnosticVisibilityChanged;
            Activated -= AltTabDiagnosticPanelActivationChanged;
            Deactivated -= AltTabDiagnosticPanelActivationChanged;
            if (reason == null)
                return;

            var foreground = capture.Accepted ? AltTabDiagnosticRole(capture, CurrentAltTabDiagnosticForeground()) : AltTabForegroundRole.None;
            var targetAtEnd = IsAltTabDiagnosticTarget(foreground);
            var result = !capture.GestureSeen ? "No Alt+Tab observed by the hook." :
                !capture.Accepted ? "Switcheroo did not accept the gesture." :
                !capture.ReleaseObserved ? "No Left Alt release observed." :
                capture.ActivationRequests == 0 ? "Release observed; no target activation requested." :
                !capture.TargetObserved && !targetAtEnd ? "Activation requested; target foreground was not observed." :
                capture.TargetLost || !targetAtEnd ? "Target foreground observed, then foreground changed." :
                "Target foreground observed at the end.";
            Debug.Assert(!capture.TargetLost || capture.TargetObserved);
            _altTabDiagnosticReport = "Switcheroo Alt+Tab diagnostic" + Environment.NewLine +
                $"{reason}. {result}" + Environment.NewLine +
                $"Native release={capture.NativeRelease}; WPF preview release={capture.WpfRelease}; activation requests={capture.ActivationRequests}" + Environment.NewLine +
                (capture.ActivationRequests > 1 ? "Foreground outcome refers to the last activation request." + Environment.NewLine : string.Empty) +
                (capture.Accepted ? $"Foreground at end: {foreground}; panel visible={IsVisible}" + Environment.NewLine : string.Empty) +
                string.Join(Environment.NewLine, capture.Events);
        }

        private void CopyAltTabDiagnostic()
        {
            if (_altTabDiagnosticReport == null)
                return;
            try
            {
                var data = new DataObject(DataFormats.UnicodeText, _altTabDiagnosticReport);
                data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 1, 0, 0, 0 }));
                Clipboard.SetDataObject(data, true);
            }
            catch (ExternalException)
            {
                _notifyIcon?.ShowBalloonTip(6000, UiStrings.Get("Could not copy diagnostic report"),
                    UiStrings.Get("The clipboard is busy. Try again from the tray menu."), Forms.ToolTipIcon.Warning);
            }
        }

        [DllImport("user32.dll", EntryPoint = "GetAncestor", ExactSpelling = true)]
        private static extern IntPtr AltTabDiagnosticGetAncestor(IntPtr window, uint flags);
    }
}
