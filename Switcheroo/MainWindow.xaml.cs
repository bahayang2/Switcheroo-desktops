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
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Forms;
using System.Windows.Interop;
using ManagedWinapi;
using ManagedWinapi.Accessibility;
using ManagedWinapi.Windows;
using Microsoft.Toolkit.Uwp.Notifications;
using Switcheroo.Core;
using Switcheroo.Core.Matchers;
using Switcheroo.Core.Highlighting;
using Switcheroo.Highlighting;
using Switcheroo.Properties;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Automation.Peers;
using Application = System.Windows.Application;
using MatchType = Switcheroo.Core.Highlighting.MatchType;
using MessageBox = System.Windows.MessageBox;
using NotifyIcon = System.Windows.Forms.NotifyIcon;
using PanelBorder = System.Windows.Controls.Border;


namespace Switcheroo
{
    public partial class MainWindow : Window
    {
        private WindowCloser _windowCloser;
        private List<AppWindowViewModel> _unfilteredWindowList;
        private readonly Dictionary<IntPtr, Guid?> _searchDesktopIds = new Dictionary<IntPtr, Guid?>();
        private readonly List<AppWindowViewModel> _rankedMatches = new();
        private readonly Dictionary<(IntPtr Handle, int ProcessId), int> _queryRecency = new();
        private string _rankedQuery;
        private int _matchCount;
        private int _resultLimit;
        private NotifyIcon _notifyIcon;
        private HotKey _hotkey;

        public static readonly RoutedUICommand CloseWindowCommand = new RoutedUICommand();
        public static readonly RoutedUICommand SwitchToWindowCommand = new RoutedUICommand();
        public static readonly RoutedUICommand ScrollListDownCommand = new RoutedUICommand();
        public static readonly RoutedUICommand ScrollListUpCommand = new RoutedUICommand();
        public static readonly RoutedUICommand DismissCommand = new RoutedUICommand();
        public static readonly RoutedUICommand CloseColumnCommand = new RoutedUICommand();
        public static readonly RoutedUICommand StartExplorerCommand = new RoutedUICommand();
        public static readonly RoutedUICommand StartNewInstanceCommand = new RoutedUICommand();
        private OptionsWindow _optionsWindow;
        private AboutWindow _aboutWindow;
        private AltTabHook _altTabHook;
        private SystemWindow _foregroundWindow;
        private bool _altTabAutoSwitch;
        private bool _suppressAltRelease;
        private bool _enterCommitsWindow;
        private DispatcherOperation _pendingAltRelease;
        private bool _openedByAltTab;
        private bool _shortcutAttempted;
        private AppWindowViewModel _shortcutTarget;
        private readonly List<(IntPtr Handle, int ProcessId)> _recentForegroundWindows = new();
        private MonitorInfo _currentMonitor; // Cache the current monitor for reloads
        private readonly VirtualDesktopManager _virtualDesktopManager = new VirtualDesktopManager();
        private readonly List<DesktopColumn> _desktopColumns = new List<DesktopColumn>();
        private HighlightService _highlightService;
        private HighlightConfigWindow _highlightConfigWindow;
        private System.Windows.Controls.ContextMenu _rowContextMenu;
        private bool _deactivatedDuringRowMenu;
        private Action _pendingRowAction;

        private readonly List<PerformanceListBox> _listBoxes = new List<PerformanceListBox>();
        private List<PerformanceListBox> _visibleListBoxes = new List<PerformanceListBox>();
        private int _activeColumnIndex = 0;

        public MainWindow()
        {
            UiStrings.Apply(Settings.Default.UiLanguage);
            InitializeComponent();
            InitializeWindowPreview();
            Closed += (_, _) => ClearWindowPreferences();
            HeaderVersion.Text = "v" + typeof(MainWindow).Assembly.GetName().Version;

            // Initialize Highlight Service
            _highlightService = new HighlightService();
            _highlightService.SaveFailed += message =>
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                    _notifyIcon?.ShowBalloonTip(6000, UiStrings.Get("Could not save highlight rules"), message, ToolTipIcon.Warning)));
            _highlightService.RulesChanged += (s, e) =>
            {
                if (this.IsVisible)
                {
                    Dispatcher.Invoke(RefreshHighlights);
                }
            };

            RebuildDesktopColumns(_virtualDesktopManager.GetDesktops());
            IsVisibleChanged += (_, _) =>
            {
                if (IsVisible) RefreshDesktopLocation();
            };

            SetUpKeyBindings();

            SetUpNotifyIcon();

            SetUpHotKey();

            SetUpAltTabHook();

            SetUpToastNotifications();

            ShowStartupNotification();
            var portable = Settings.Default.Properties[nameof(Settings.PinnedProcesses)].Provider as PortableSettingsProvider;
            if (portable?.RecoveryNotice is string recovery)
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                    _notifyIcon?.ShowBalloonTip(8000, UiStrings.Get("Switcheroo settings recovery"),
                        recovery + " " + UiStrings.Get("Open Options for recovery actions."), ToolTipIcon.Warning)));

            Opacity = 0;

            // Preload data to eliminate lag on first toggle
            PreloadData();
        }

        // Prevent UI Automation apps from crawling this window.
        // If many windows are open (and thus a lot ListBoxItems), we can't guarantee opening < 300ms otherwise.
        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new SilentWindowAutomationPeer(this);
        }

        // Both column layouts use non-virtualizing panels. Reuse only detached row shells,
        // not the windows or selection that occupied them before a search.
        private sealed class DesktopListBox : PerformanceListBox
        {
            private readonly Stack<ListBoxItem> _spareRows = new();

            protected override void ClearContainerForItemOverride(DependencyObject element, object item)
            {
                base.ClearContainerForItemOverride(element, item);
                if (_spareRows.Count < 24 && element is ListBoxItem row && !row.IsSelected &&
                    !row.IsKeyboardFocusWithin && !row.IsMouseCaptureWithin && row.ContextMenu?.IsOpen != true)
                    _spareRows.Push(row);
            }

            protected override DependencyObject GetContainerForItemOverride()
            {
                while (_spareRows.TryPop(out var row))
                    if (row.Parent == null && VisualTreeHelper.GetParent(row) == null)
                        return row;
                return base.GetContainerForItemOverride();
            }
        }

        private class DesktopColumn
        {
            public DesktopColumn(VirtualDesktop desktop, ObservableCollection<AppWindowViewModel> windows, PerformanceListBox listBox,
                ColumnDefinition columnDefinition, DockPanel panel, Border header, Border headerIndicator, TextBlock location)
            {
                Desktop = desktop;
                Windows = windows;
                ListBox = listBox;
                ColumnDefinition = columnDefinition;
                Panel = panel;
                Header = header;
                HeaderIndicator = headerIndicator;
                Location = location;
            }

            public VirtualDesktop Desktop { get; private set; }
            public ObservableCollection<AppWindowViewModel> Windows { get; }
            public List<AppWindowViewModel> DisplayOrder { get; set; } = new List<AppWindowViewModel>();
            public PerformanceListBox ListBox { get; private set; }
            public ColumnDefinition ColumnDefinition { get; private set; }
            public DockPanel Panel { get; private set; }
            public Border Header { get; }
            public Border HeaderIndicator { get; }
            public TextBlock Location { get; }
            public bool IsActive { get; set; }
        }

        /// =================================

        #region Private Methods

        /// =================================

        private void SetUpKeyBindings()
        {
            // Enter and Esc bindings are not executed before the keys have been released.
            // This is done to prevent that the window being focused after the key presses
            // to get 'KeyUp' messages.

            KeyDown += (sender, args) =>
            {
                var key = (args.Key == Key.System) ? args.SystemKey : args.Key;

                // Opacity is set to 0 right away so it appears that action has been taken right away...
                if (key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Control) &&
                    args.OriginalSource is not System.Windows.Controls.Primitives.ButtonBase && !IsWindowActionOpen &&
                    GetSelectedWindowHandle() != IntPtr.Zero)
                {
                    _enterCommitsWindow = true;
                    Opacity = 0;
                }
                else if ((args.Key == Key.Escape) || (args.Key == Key.Q && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)))
                {
                    Opacity = 0;
                }
            };

            KeyUp += (sender, args) =>
            {
                var key = (args.Key == Key.System) ? args.SystemKey : args.Key;

                // Debugging output
                // Console.WriteLine("KeyUp: " + key + " Modifiers: " + Keyboard.Modifiers + " AutoSwitch: " + _altTabAutoSwitch + " SystemKey: " + args.SystemKey);

                // ... But only when the keys are release, the action is actually executed
                if (key == Key.Enter && _enterCommitsWindow)
                {
                    _enterCommitsWindow = false;
                    Switch();
                }
                // Handle both Esc key and Alt+Q to dismiss Switcheroo
                else if ((args.Key == Key.Escape) || (args.Key == Key.Q && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)))
                {
                    HideWindow();
                }
                // This case handles when the user Presses and Releases the Left Alt key alone (note that args.SystemKey is used for Alt key) -> this would only happen while the window is open (for instance in search mode)
                else if (args.SystemKey == Key.LeftAlt && !Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !IsWindowActionOpen)
                {
                    Switch(diagnoseAltRelease: true);
                }
            };
        }

        public static readonly DependencyProperty ExpandTitlesProperty =
            DependencyProperty.Register(nameof(ExpandTitles), typeof(bool), typeof(MainWindow));

        public bool ExpandTitles
        {
            get => (bool)GetValue(ExpandTitlesProperty);
            set => SetValue(ExpandTitlesProperty, value);
        }

        protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var modifiers = Keyboard.Modifiers;
            // The IME can consume Escape down but leave the panel a normal Escape up.
            if (e.ImeProcessedKey == Key.Escape)
                _suppressEscapeRelease = true;
            if (EmptySearchState.IsKeyboardFocusWithin)
            {
                RoutedCommand command = (key, modifiers) switch
                {
                    (Key.A, ModifierKeys.Control) => ApplicationCommands.SelectAll,
                    (Key.Z, ModifierKeys.Control) => ApplicationCommands.Undo,
                    (Key.Y, ModifierKeys.Control) => ApplicationCommands.Redo,
                    (Key.Back, ModifierKeys.Control) => EditingCommands.DeletePreviousWord,
                    (Key.Delete, ModifierKeys.Control) => EditingCommands.DeleteNextWord,
                    (Key.Back, ModifierKeys.None) => EditingCommands.Backspace,
                    (Key.Delete, ModifierKeys.None) => EditingCommands.Delete,
                    _ => null
                };
                if (command != null)
                {
                    FocusSearch();
                    command.Execute(null, tb);
                    e.Handled = true;
                    return;
                }
                if (modifiers is ModifierKeys.None or ModifierKeys.Shift &&
                    key is >= Key.D0 and <= Key.Z or >= Key.NumPad0 and <= Key.Divide or
                        >= Key.OemSemicolon and <= Key.OemBackslash or Key.ImeProcessed or Key.DeadCharProcessed)
                    Keyboard.Focus(tb);
            }
            // Function-key commands remain reachable before releasing Alt in the Alt+Tab panel.
            bool panelFunctionKey = modifiers is ModifierKeys.None or ModifierKeys.Alt;
            if (key is Key.LeftCtrl or Key.RightCtrl && !e.IsRepeat)
                ShowJumpHints(HasSearchQuery);
            if (modifiers == ModifierKeys.Control && HasSearchQuery && !IsWindowActionOpen &&
                key is >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9)
            {
                e.Handled = true;
                if (!e.IsRepeat)
                    JumpToRank(key >= Key.NumPad0 ? key - Key.NumPad0 : key - Key.D0);
            }
            else if (key == Key.G && modifiers == ModifierKeys.Control && Settings.Default.GroupAppWindows &&
                !HasSearchQuery && !IsWindowActionOpen)
            {
                e.Handled = true;
                if (!e.IsRepeat) ToggleSelectedAppGroup();
            }
            else if (key == Key.S && !IsSearchCommandBlocked && !TitleFormatter.Anonymize &&
                ((modifiers == ModifierKeys.Control && HasSearchQuery) ||
                 modifiers == (ModifierKeys.Control | ModifierKeys.Shift)))
            {
                e.Handled = true;
                if (!e.IsRepeat) OpenSavedSearchEditor(manage: modifiers.HasFlag(ModifierKeys.Shift));
            }
            else if (key == Key.L && modifiers == ModifierKeys.Control && !IsSearchCommandBlocked)
            {
                e.Handled = true;
                if (!e.IsRepeat) EditKeywords(select: true);
            }
            else if (key == Key.Enter && modifiers == ModifierKeys.Control && !IsWindowActionOpen)
            {
                e.Handled = true;
                if (!e.IsRepeat) BringSelectionHere();
            }
            else if (HandleFilterKey(key, modifiers))
                e.Handled = true;
            else if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key is Key.Left or Key.Right &&
                !(tb.IsKeyboardFocusWithin && tb.Text.Length > 0) &&
                !FilterPopup.IsOpen && !HelpPopup.IsOpen && !IsWindowActionOpen)
            {
                e.Handled = true;
                if (!e.IsRepeat)
                    MoveSelectionToAdjacentDesktop(key == Key.Left ? -1 : 1);
            }
            else if (key == Key.F4 && modifiers == ModifierKeys.None && !IsSearchCommandBlocked)
            {
                e.Handled = true;
                if (e.IsRepeat) return;
                if (FilterPopup.IsOpen) FilterPopup.IsOpen = false;
                else OpenFilterMenu();
            }
            else if (key == Key.F5 && modifiers == ModifierKeys.None && !IsSearchCommandBlocked)
            {
                e.Handled = true;
                if (!e.IsRepeat) LoadData(InitialFocus.NextItem);
            }
            else if (key == Key.F7 && (modifiers == ModifierKeys.None || (_openedByAltTab && modifiers == ModifierKeys.Alt)) &&
                !IsWindowActionOpen && Settings.Default.WindowPreviewEnabled && !TitleFormatter.Anonymize)
            {
                e.Handled = true;
                if (e.IsRepeat) return;
                _previewPaused = !_previewPaused;
                UpdateWindowPreview();
            }
            else if ((key == Key.F1 && panelFunctionKey) || (key == Key.Escape && (HelpPopup.IsOpen || _suppressEscapeRelease)))
            {
                e.Handled = true;
                if (key == Key.Escape)
                    _suppressEscapeRelease = true;
                if (!e.IsRepeat && (key == Key.F1 || HelpPopup.IsOpen))
                    ToggleHelp();
            }
            else if (key == Key.F2 && panelFunctionKey && !IsWindowActionOpen)
            {
                if (!e.IsRepeat) ExpandTitles = !ExpandTitles;
                e.Handled = true;
            }
            else if ((key == Key.F3 && panelFunctionKey) ||
                (key == Key.S && modifiers == ModifierKeys.Alt && (!_openedByAltTab || !HasAltSearchAssignment)))
            {
                e.Handled = true;
                FocusSearch();
            }
            else if ((key == Key.F10 && (modifiers & ~ModifierKeys.Alt) == ModifierKeys.Shift) || key == Key.Apps)
            {
                e.Handled = OpenSelectedWindowActions();
            }
            else if (key == Key.End && modifiers == ModifierKeys.Control && HasSearchQuery && _matchCount > _rankedMatches.Count)
            {
                e.Handled = true;
                ShowRemaining_Click(this, e);
            }
            else if (key == Key.Tab && HasSearchQuery && modifiers is ModifierKeys.None or ModifierKeys.Shift)
            {
                e.Handled = true;
                int direction = modifiers == ModifierKeys.Shift ? -1 : 1;
                if (_rankedMatches.Count == 0)
                    CycleRepair(direction);
                else
                    CycleSearchResult(direction);
            }
            else if (GetAppShortcutSlot(key) is int slot)
            {
                e.Handled = true;
                if (!e.IsRepeat)
                    SelectAppShortcut(slot);
            }
            base.OnPreviewKeyDown(e);
        }

        protected override void OnPreviewKeyUp(System.Windows.Input.KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl)
                ShowJumpHints(false);
            if (key == Key.LeftAlt)
            {
                AltTabDiagnosticWpfRelease(e.Handled);
                if (_suppressAltRelease)
                {
                    _suppressAltRelease = false;
                    e.Handled = true;
                }
            }
            if (_suppressEscapeRelease && (key == Key.Escape || e.ImeProcessedKey == Key.Escape))
            {
                _suppressEscapeRelease = false;
                e.Handled = true;
            }
            else if (key == Key.Escape && (HelpPopup.IsOpen || FilterPopup.IsOpen))
            {
                // The panel can receive Escape up without the matching key down.
                if (HelpPopup.IsOpen) ToggleHelp();
                else FilterPopup.IsOpen = false;
                e.Handled = true;
            }
            if (!e.Handled && (GetAppShortcutSlot(key).HasValue ||
                (key == Key.LeftAlt && FinishAltTab(Keyboard.Modifiers.HasFlag(ModifierKeys.Control), fromWpf: true))))
                e.Handled = true;
            base.OnPreviewKeyUp(e);
        }

        private void AltTabReleased(bool ctrlDown)
        {
            if (!_openedByAltTab || !IsVisible || IsWindowActionOpen || (!_altTabAutoSwitch && !_shortcutAttempted))
                return;

            // Finish even when Windows leaves another app in the foreground and WPF never sees KeyUp.
            CancelPendingAltRelease();
            _pendingAltRelease = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                _pendingAltRelease = null;
                if (_openedByAltTab && IsVisible)
                    FinishAltTab(ctrlDown);
            }));
        }

        private bool FinishAltTab(bool ctrlDown, bool fromWpf = false)
        {
            AltTabDiagnosticSubmission(ctrlDown, fromWpf);
            if (ctrlDown && _openedByAltTab && _altTabAutoSwitch && !_shortcutAttempted &&
                !IsWindowActionOpen && _sameAppWindows == null)
            {
                FocusSearch();
                return true;
            }
            if (IsWindowActionOpen || (!_shortcutAttempted && (!_altTabAutoSwitch || ctrlDown)))
                return false;

            CancelPendingAltRelease();
            if (!FinishAppShortcut(ctrlDown))
                Switch(afterAltRelease: true);
            return true;
        }

        private void CancelPendingAltRelease()
        {
            _pendingAltRelease?.Abort();
            _pendingAltRelease = null;
        }

        private int? GetAppShortcutSlot(Key key)
        {
            if (!_openedByAltTab || !IsVisible || IsWindowActionOpen || Keyboard.Modifiers != ModifierKeys.Alt)
                return null;

            var slot = AppShortcuts.GetSlot(key);
            // Preserve Alt+N for opening a new instance unless the user assigned the key.
            return key == Key.N && !HasWindowShortcut(slot.Value) && AppShortcuts.Read(Settings.Default.AppShortcutProcesses)[slot.Value] == null
                ? null : slot;
        }

        private void SelectAppShortcut(int digit)
        {
            _shortcutAttempted = true;
            // Rank observed foreground windows first, then use the normal Windows window order for unobserved ones.
            var matches = _unfilteredWindowList.Where(row => (row.AppShortcut == digit || row.WindowShortcut == digit)
                && row.IsOriginalWindowOpen && (row.WindowShortcut != digit || HasWindowShortcut(digit)))
                .OrderBy(row =>
                {
                    int index = _recentForegroundWindows.IndexOf((row.HWnd, row.OriginalProcessId));
                    return index < 0 ? int.MaxValue : index;
                }).ToList();
            int previous = _shortcutTarget?.AppShortcut == digit || _shortcutTarget?.WindowShortcut == digit
                ? matches.FindIndex(row => row.HWnd == _shortcutTarget.HWnd) : -1;
            _shortcutTarget = null;
            if (matches.Count == 0)
                return;

            var target = matches[(previous + 1) % matches.Count];
            var list = _visibleListBoxes.FirstOrDefault(box => box.Items.Contains(target));
            if (list == null && tb.IsEnabled && tb.Text.Length > 0)
            {
                // A bound app remains selectable even if the current search filtered it out.
                var handle = target.HWnd;
                var pid = target.OriginalProcessId;
                tb.Clear(); // TextChanged restores the unfiltered rows.
                _shortcutAttempted = true;
                target = _unfilteredWindowList.Find(row => row.HWnd == handle && row.OriginalProcessId == pid &&
                    (row.WindowShortcut == digit || row.AppShortcut == digit));
                list = target == null ? null : _visibleListBoxes.FirstOrDefault(box => box.Items.Contains(target));
            }
            if (list == null && target != null)
                list = ExpandGroupFor(target)?.ListBox;
            if (list == null)
                return;

            list.SelectedItems.Clear();
            list.SelectedItem = target;
            SetActiveColumn(_listBoxes.IndexOf(list));
            _shortcutAttempted = true;
            _shortcutTarget = target;
        }

        private bool FinishAppShortcut(bool ctrlDown)
        {
            if (!_shortcutAttempted)
                return false;

            var target = _shortcutTarget;
            ClearAppShortcut();
            if (!ctrlDown && target != null && GetSelectedWindowHandle() == target.HWnd && target.IsOriginalWindowOpen)
            {
                SwitchAndHide(() =>
                {
                    if (target.IsOriginalWindowOpen)
                        AltTabDiagnosticActivate(target.AppWindow, fromAltRelease: true);
                }, afterAltRelease: true);
            }
            else if (!tb.IsEnabled)
            {
                FocusSearch();
            }
            return true;
        }

        private void ClearAppShortcut()
        {
            _shortcutAttempted = false;
            _shortcutTarget = null;
        }

        private void SetUpHotKey()
        {
            _hotkey = new HotKey();
            _hotkey.LoadSettings();

            Application.Current.Properties["hotkey"] = _hotkey;

            _hotkey.HotkeyPressed += hotkey_HotkeyPressed;
            try
            {
                _hotkey.Enabled = Settings.Default.EnableHotKey;
            }
            catch (HotkeyAlreadyInUseException)
            {
                var boxText = UiStrings.Get("The current hotkey for activating Switcheroo is in use by another program.") +
                              Environment.NewLine +
                              Environment.NewLine +
                              UiStrings.Get("You can change the hotkey by right-clicking the Switcheroo icon in the system tray and choosing 'Options'.");
                MessageBox.Show(boxText, UiStrings.Get("Hotkey already in use"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void SetUpAltTabHook()
        {
            _altTabHook = new AltTabHook { AcceptForeground = window => !IsTaskView(window) };
            _altTabHook.Pressed += AltTabPressed;
            _altTabHook.Released += AltTabReleased;
            SetUpSameAppHook();
            var foreground = new AccessibleEventListener
            {
                MinimalEventType = AccessibleEventType.EVENT_SYSTEM_FOREGROUND,
                MaximalEventType = AccessibleEventType.EVENT_SYSTEM_FOREGROUND
            };
            foreground.EventOccurred += (_, e) =>
            {
                AltTabDiagnosticForeground(e);
                RememberForeground(e.HWnd);
            };
            foreground.Enabled = true;
            Closed += (_, _) => foreground.Dispose();
        }

        private void RememberForeground(IntPtr handle)
        {
            if (handle == IntPtr.Zero)
                return;
            int pid = new AppWindow(handle).ProcessId;
            if (pid == 0)
                return;
            var key = (handle, pid);
            _recentForegroundWindows.Remove(key);
            _recentForegroundWindows.Insert(0, key);
            if (_recentForegroundWindows.Count > 256)
                _recentForegroundWindows.RemoveAt(256);
        }

        private int _rowWheelRemainder;
        private int _columnWheelRemainder;

        private void MainWindow_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            var modifiers = Keyboard.Modifiers;
            if (modifiers == ModifierKeys.None && e.OriginalSource is Visual source &&
                ((TagScroll.ScrollableHeight > 0 && TagScroll.IsAncestorOf(source)) ||
                 (RepairScroll.ScrollableHeight > 0 && RepairScroll.IsAncestorOf(source))))
                return;

            NavigateWheel(e.Delta, modifiers);
            e.Handled = true;
        }

        private void NavigateWheel(int delta, ModifierKeys mods)
        {
            // Alt+Shift => move between lists (columns)
            bool altShift = (mods & (ModifierKeys.Alt | ModifierKeys.Shift)) == (ModifierKeys.Alt | ModifierKeys.Shift);
            ref int remainder = ref (altShift ? ref _columnWheelRemainder : ref _rowWheelRemainder);
            int threshold = altShift ? 360 : 180;
            remainder += delta;
            while (Math.Abs(remainder) >= threshold)
            {
                var scrollUpLeft = remainder > 0;
                remainder += scrollUpLeft ? -threshold : threshold;
                if (altShift)
                {
                    int count = _visibleListBoxes.Count;
                    if (count > 0)
                    {
                        int next = (_activeColumnIndex + (scrollUpLeft ? -1 : +1) + count) % count;
                        SetActiveColumn(_listBoxes.IndexOf(_visibleListBoxes[next]));
                    }
                }
                else
                {
                    MoveSelection(scrollUpLeft ? -1 : 1, wrap: false);
                }
            }
        }

        private void SetUpNotifyIcon()
        {
            var icon = new System.Drawing.Icon(Properties.Resources.icon, System.Windows.Forms.SystemInformation.SmallIconSize);

            var runOnStartupMenuItem = new ToolStripMenuItem("Run on &Startup")
            {
                Checked = new AutoStart().IsEnabled
            };
            runOnStartupMenuItem.Click += (s, e) => RunOnStartup(runOnStartupMenuItem);

            var diagnostic = CreateAltTabDiagnosticMenuItem();
            var menu = new ContextMenuStrip();
            menu.Items.AddRange(new ToolStripItem[]
            {
                new ToolStripMenuItem("&Options", null, (s, e) => Options()),
                new ToolStripMenuItem("&Process highlights…", null, (s, e) =>
                {
                    EnsureHighlightConfigWindow();
                    _highlightConfigWindow.Show();
                    _highlightConfigWindow.Activate();
                }),
                runOnStartupMenuItem,
                new ToolStripSeparator(),
                new ToolStripMenuItem("&About", null, (s, e) => About()),
                diagnostic,
                new ToolStripSeparator(),
                new ToolStripMenuItem("E&xit", null, (s, e) => Quit())
            });

            void UpdateTheme() => UpdateTrayMenuTheme(menu, diagnostic.DropDown);
            void UpdateLanguage(object sender, EventArgs args)
            {
                RefreshSearchChrome();
                menu.AccessibleName = UiStrings.Get("Switcheroo notification area menu");
                menu.Items[0].Text = UiStrings.Get("&Options");
                menu.Items[1].Text = UiStrings.Get("&Process highlights…");
                runOnStartupMenuItem.Text = UiStrings.Get("Run on &Startup");
                runOnStartupMenuItem.AccessibleDescription = UiStrings.Get("Start Switcheroo when you sign in to Windows.");
                menu.Items[4].Text = UiStrings.Get("&About");
                menu.Items[7].Text = UiStrings.Get("E&xit");
            }
            UiStrings.Changed += UpdateLanguage;
            UpdateLanguage(null, EventArgs.Empty);
            EventHandler onThemeChanged = (_, _) => UpdateTheme();
            Theme.Changed += onThemeChanged;
            menu.Opening += (_, _) =>
            {
                runOnStartupMenuItem.Checked = new AutoStart().IsEnabled;
                UpdateTheme(); // Also picks up Windows high contrast changes before the menu opens.
            };
            UpdateTheme();

            // NotifyIcon supplies the shell anchor, keyboard invocation, and dismissal.
            _notifyIcon = new NotifyIcon
            {
                Text = "Switcheroo",
                Icon = icon,
                ContextMenuStrip = menu,
                Visible = true
            };
            Closed += (s, e) =>
            {
                Theme.Changed -= onThemeChanged;
                UiStrings.Changed -= UpdateLanguage;
                _notifyIcon.Dispose();
                _notifyIcon = null;
                menu.Dispose();
                icon.Dispose();
            };
        }

        private void SetUpToastNotifications()
        {
            // Register the app for toast notifications with a unique AUMID
            ToastNotificationManagerCompat.OnActivated += toastArgs =>
            {
                // Handle toast activation if needed (e.g., when user clicks the notification)
            };
        }

        private static void RunOnStartup(ToolStripMenuItem menuItem)
        {
            var autoStart = new AutoStart();
            try
            {
                autoStart.IsEnabled = !autoStart.IsEnabled;
            }
            catch (AutoStartException e)
            {
                MessageBox.Show(e.Message, UiStrings.Get("Error"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                menuItem.Checked = autoStart.IsEnabled;
            }
        }

        private void RebuildDesktopColumns(IReadOnlyList<VirtualDesktop> desktops)
        {
            ColumnsGrid.ColumnDefinitions.Clear();
            ColumnsGrid.Children.Clear();
            _desktopColumns.Clear();
            _listBoxes.Clear();

            for (int i = 0; i < desktops.Count; i++)
            {
                var desktop = desktops[i];
                var columnDefinition = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
                ColumnsGrid.ColumnDefinitions.Add(columnDefinition);

                var panel = new DockPanel
                {
                    LastChildFill = true,
                    ClipToBounds = true
                };
                Grid.SetColumn(panel, i);

                var header = new Border { CornerRadius = new CornerRadius(4, 4, 0, 0), Padding = new Thickness(8, 4, 8, 4) };
                header.SetResourceReference(PanelBorder.BackgroundProperty, "ControlBackgroundBrush");
                header.SetResourceReference(PanelBorder.BorderBrushProperty, "SubtleBorderBrush");
                header.BorderThickness = new Thickness(0, 0, 0, 1);
                var headerContents = new DockPanel();
                var indicator = new Border { Width = 4, Height = 12, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 8, 0) };
                DockPanel.SetDock(indicator, Dock.Left);
                headerContents.Children.Add(indicator);
                var location = new TextBlock
                {
                    Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    FontSize = 12, FontWeight = FontWeights.SemiBold, Visibility = Visibility.Collapsed
                };
                location.SetResourceReference(TextBlock.TextProperty, "Ui.Here");
                location.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                DockPanel.SetDock(location, Dock.Right);
                headerContents.Children.Add(location);
                headerContents.Children.Add(new TextBlock
                {
                    Text = desktop.Name,
                    ToolTip = desktop.Name,
                    Style = (Style)FindResource("DesktopHeaderStyle")
                });
                header.Child = headerContents;
                DockPanel.SetDock(header, Dock.Top);
                panel.Children.Add(header);

                var listBox = new DesktopListBox
                {
                    Name = "ListBoxDesktop" + i,
                    Style = ColumnsGrid.TryFindResource("ColumnListBoxStyle") as Style,
                    ItemTemplate = ColumnsGrid.TryFindResource("WindowItemTemplate") as DataTemplate,
                    ToolTip = desktop.Name
                };
                listBox.GotFocus += ListBox_GotFocus;
                listBox.SelectionChanged += (_, _) => UpdateWindowActionsButton();
                panel.Children.Add(listBox);

                ColumnsGrid.Children.Add(panel);

                var windows = new ObservableCollection<AppWindowViewModel>();
                listBox.ItemsSource = windows;

                WireDesktopFilter(header, desktop);
                _desktopColumns.Add(new DesktopColumn(desktop, windows, listBox, columnDefinition, panel, header, indicator, location));
                _listBoxes.Add(listBox);
            }

            _visibleListBoxes = _listBoxes.Where(lb => lb.Visibility == Visibility.Visible).ToList();
        }

        private void RebuildDesktopColumnsIfNeeded()
        {
            var desktops = _virtualDesktopManager.GetDesktops();

            bool needsRebuild = _desktopColumns.Count != desktops.Count;
            if (!needsRebuild)
            {
                for (int i = 0; i < desktops.Count; i++)
                {
                    if (_desktopColumns[i].Desktop.Id != desktops[i].Id || _desktopColumns[i].Desktop.Name != desktops[i].Name)
                    {
                        needsRebuild = true;
                        break;
                    }
                }
            }

            if (needsRebuild)
            {
                RebuildDesktopColumns(desktops);
            }
        }

        private void PreloadData()
        {
            // This creates the window list and fetches icons into the MemoryCache
            // while the window is still invisible. This eliminates the lag on first toggle.
            LoadData(InitialFocus.NextItem);

            // Hide immediately so it doesn't flicker
            HideWindow();
        }

        private void LoadData(InitialFocus focus)
        {
            // Use cached monitor if available, otherwise will fall back to primary screen
            LoadData(focus, _currentMonitor);
        }

        private void LoadData(InitialFocus focus, MonitorInfo monitor)
        {
            RefreshQuickSettingsAccess();
            bool isReload = this.IsVisible;
            if (!isReload)
                _expandedAppGroups.Clear();
            var selectedWindowHandle = GetSelectedWindowHandle();
            var activeDesktopId = GetActiveDesktopId();

            RebuildDesktopColumnsIfNeeded();
            if (isReload) RefreshDesktopLocation();

            if (monitor == null)
            {
                monitor = _currentMonitor ?? MonitorHelper.GetMonitorFromCursor();
            }

            // Cache for future reloads
            if (monitor != null)
            {
                _currentMonitor = monitor;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();

            // 1. Fetch Windows
            var pinnedProcesses = Settings.Default.PinnedProcesses;
            var pinnedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (pinnedProcesses != null)
            {
                foreach (string process in pinnedProcesses)
                    if (!string.IsNullOrWhiteSpace(process))
                        pinnedNames.Add(process.Trim());
            }
            var shortcutDigits = AppShortcuts.Read(Settings.Default.AppShortcutProcesses)
                .Select((app, digit) => (app, digit)).Where(slot => slot.app != null)
                .ToDictionary(slot => slot.app, slot => slot.digit, AppShortcuts.AppComparer);
            PruneWindowPreferences();
            var previousWindows = _unfilteredWindowList;
            _unfilteredWindowList = (_sameAppWindows ?? new WindowFinder().GetWindows()).Select(window =>
            {
                var vm = new AppWindowViewModel(window);
                vm.AppPinned = pinnedNames.Contains(vm.ProcessTitle?.Trim());
                if (shortcutDigits.Count != 0 && vm.AppKey is { } app &&
                    shortcutDigits.TryGetValue(app, out int digit))
                {
                    vm.AppShortcut = digit;
                }
                ApplyWindowPreferences(vm);
                var rule = _highlightService.FindMatch(vm.ProcessTitle);
                vm.ApplyHighlight(rule, false);
                return vm;
            }).ToList();
            PopulateWindowMonitors(monitor);

            long tFetch = sw.ElapsedMilliseconds;

            // The foreground window stays at the top (Index 0)
            var firstWindow = _unfilteredWindowList.FirstOrDefault();

            TitleFormatter.FormatTitlesForDisplay(_unfilteredWindowList);

            long tFormat = sw.ElapsedMilliseconds;

            var desktopWindowLists = _desktopColumns.ToDictionary(c => c.Desktop.Id, c => new List<AppWindowViewModel>());
            var unmatchedWindows = new List<AppWindowViewModel>();
            _searchDesktopIds.Clear();

            foreach (var window in _unfilteredWindowList)
            {
                var desktopId = GetWindowDesktopId(window.HWnd);
                _searchDesktopIds[window.HWnd] = desktopId;
                if (desktopId.HasValue && desktopWindowLists.ContainsKey(desktopId.Value))
                {
                    desktopWindowLists[desktopId.Value].Add(window);
                }
                else
                {
                    unmatchedWindows.Add(window);
                }
            }

            // A same-app gesture intentionally omits other live windows.
            if (previousWindows != null && _sameAppWindows == null)
                foreach (var previous in previousWindows)
                    if (!_searchDesktopIds.ContainsKey(previous.HWnd))
                        WindowHandleToIconConverter.Forget(previous);

            if (unmatchedWindows.Count > 0 && _desktopColumns.Count > 0)
            {
                desktopWindowLists[_desktopColumns[0].Desktop.Id].AddRange(unmatchedWindows);
            }

            long tGrouping = sw.ElapsedMilliseconds;

            _windowCloser ??= new WindowCloser();

            long tWindowCloser = sw.ElapsedMilliseconds;

            foreach (var column in _desktopColumns)
            {
                column.DisplayOrder = desktopWindowLists[column.Desktop.Id];
                RefreshDesktopRows(column, PresentDesktopRows(column, searching: false));
            }

            long tBinding = sw.ElapsedMilliseconds;

            if (monitor != null)
            {
                CenterWindow(monitor);
            }
            else
            {
                ConfigureColumnLayout();
            }

            long tLayout = sw.ElapsedMilliseconds;

            // Restore searching state
            bool isSearching = isReload && HasSearchQuery;

            if (isSearching)
            {
                SetActiveColumn(GetInitialActiveColumnIndex(true, firstWindow, activeDesktopId), focus, false);
                FilterList(tb.Text);
                activeDesktopId = GetActiveDesktopId();
            }
            else
            {
                if (!isReload || !tb.IsEnabled)
                {
                    tb.TextChanged -= TextChanged;
                    tb.Clear();
                    tb.TextChanged += TextChanged;
                }
                if (!isReload)
                    ResetSearchHistory();
                _rankedMatches.Clear();
                _rankedQuery = null;
                ShowRemainingButton.Visibility = Visibility.Collapsed;

                if (tb.IsEnabled) tb.Focus();
            }

            // 3. Restore Selection for ALL columns
            long tBeforeSelection = sw.ElapsedMilliseconds;
            if (!isSearching)
                RestoreSelectionAfterLoad(selectedWindowHandle, isReload);
            else if (_rankedMatches.FirstOrDefault(row => row.HWnd == selectedWindowHandle) is { } restored)
            {
                SelectSearchResult(restored);
                activeDesktopId = GetActiveDesktopId();
            }
            long tAfterSelection = sw.ElapsedMilliseconds;

            // 4. Determine Active Column & Focus
            int newActiveIndex = GetInitialActiveColumnIndex(isReload, firstWindow, activeDesktopId);
            if (!isReload)
            {
                var column = _desktopColumns[newActiveIndex];
                var originalOrder = column.DisplayOrder;
                if (originalOrder.Count > 0)
                {
                    int initialIndex = focus == InitialFocus.PreviousItem ? originalOrder.Count - 1 : Math.Min(1, originalOrder.Count - 1);
                    var target = originalOrder[initialIndex];
                    if (Settings.Default.GroupAppWindows && !column.Windows.Contains(target))
                    {
                        // Prefer the next visible group; if all windows belong to one app, keep switching within it.
                        var groupStarts = originalOrder.Where(row => column.Windows.Contains(row) &&
                            (row.AppKey == null ? row != originalOrder[0] : !AppShortcuts.AppComparer.Equals(row.AppKey, originalOrder[0].AppKey)));
                        var visibleTarget = focus == InitialFocus.PreviousItem ? groupStarts.LastOrDefault() : groupStarts.FirstOrDefault();
                        if (visibleTarget != null)
                            target = visibleTarget;
                        else
                        {
                            _expandedAppGroups.Add(GroupKey(column, target));
                            RebindDesktopRows(column, PresentDesktopRows(column, searching: false));
                        }
                    }
                    column.ListBox.SelectedItem = target;
                }
            }
            long tBeforeSetActiveColumn = sw.ElapsedMilliseconds;

            // Activate the calculated column
            SetActiveColumn(newActiveIndex, focus, false);
            UpdateSearchPresentation();
            RefreshFilterChoices();

            long tAfterSetActiveColumn = sw.ElapsedMilliseconds;

            // Ensure the active item is visible
            var currentActive = _visibleListBoxes[_activeColumnIndex];
            if (currentActive.SelectedItem != null)
            {
                currentActive.ScrollIntoView(currentActive.SelectedItem);
            }

#if DEBUG
            long tScrollIntoView = sw.ElapsedMilliseconds;
            if (tScrollIntoView > 150)
            {
                // [PROFILE] Output results
                Console.WriteLine($"[PROFILE] LoadData timings (ms):" +
                                $" FetchWindows={tGrouping}ms" +
                                $" DesktopGrouping={tGrouping - tFormat}ms" +
                                $" WindowCloser={tWindowCloser - tGrouping}ms" +
                                $" Binding={tBinding - tWindowCloser}ms" +
                                $" Layout={tLayout - tBinding}ms" +
                                $" SelectionRestore={tAfterSelection - tBeforeSelection}ms" +
                                $" SetActiveColumn={tAfterSetActiveColumn - tBeforeSetActiveColumn}ms" +
                                $" ScrollIntoView={tScrollIntoView - tAfterSetActiveColumn}ms" +
                                $" Total={tScrollIntoView}ms");
            }
#endif
        }

        private static System.Windows.Controls.ScrollViewer GetScrollViewer(System.Windows.DependencyObject o)
        {
            if (o is System.Windows.Controls.ScrollViewer sv) return sv;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                var child = VisualTreeHelper.GetChild(o, i);
                var result = GetScrollViewer(child);
                if (result != null) return result;
            }
            return null;
        }

        private static bool AreWindowsRelated(SystemWindow window1, SystemWindow window2)
        {
            return window1.HWnd == window2.HWnd || window1.Process.Id == window2.Process.Id;
        }

        private Guid? GetActiveDesktopId()
        {
            if (_activeColumnIndex < 0 || _activeColumnIndex >= _visibleListBoxes.Count)
                return null;

            var active = _visibleListBoxes[_activeColumnIndex];
            return _desktopColumns.Find(column => column.ListBox == active)?.Desktop.Id;
        }

        private IntPtr GetSelectedWindowHandle()
        {
            if (_visibleListBoxes.Count == 0 || _activeColumnIndex < 0 || _activeColumnIndex >= _visibleListBoxes.Count)
            {
                return IntPtr.Zero;
            }

            var selectedWindow = _visibleListBoxes[_activeColumnIndex].SelectedItem as AppWindowViewModel;
            return selectedWindow != null ? selectedWindow.HWnd : IntPtr.Zero;
        }

        private Guid? GetWindowDesktopId(IntPtr hWnd)
        {
            try
            {
                return _virtualDesktopManager.GetWindowDesktopId(hWnd);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private int GetDesktopIndexForWindow(IntPtr hWnd)
        {
            var desktopId = GetWindowDesktopId(hWnd);
            if (!desktopId.HasValue)
            {
                return 0;
            }

            int desktopIndex = _desktopColumns.FindIndex(c => c.Desktop.Id == desktopId.Value);
            return desktopIndex >= 0 ? desktopIndex : 0;
        }

        private void RestoreSelectionAfterLoad(IntPtr selectedWindowHandle, bool isReload)
        {
            foreach (var column in _desktopColumns)
            {
                var collection = column.Windows;
                if (collection == null || collection.Count == 0)
                {
                    continue;
                }

                if (selectedWindowHandle != IntPtr.Zero)
                {
                    var match = collection.FirstOrDefault(w => w.HWnd == selectedWindowHandle);
                    if (match != null)
                    {
                        column.ListBox.SelectedItem = match;
                        continue;
                    }
                }

                if (isReload)
                {
                    int oldIndex = Math.Min(_activeColumnIndex, collection.Count - 1);
                    column.ListBox.SelectedIndex = Math.Max(0, oldIndex);
                }
            }
        }

        private int GetInitialActiveColumnIndex(bool isReload, AppWindowViewModel firstWindow, Guid? activeDesktopId)
        {
            int newActiveIndex = isReload
                ? _desktopColumns.FindIndex(column => column.Desktop.Id == activeDesktopId)
                : firstWindow != null ? GetDesktopIndexForWindow(firstWindow.HWnd) : 0;

            if (newActiveIndex < 0 || newActiveIndex >= _listBoxes.Count)
            {
                newActiveIndex = 0;
            }

            if (_listBoxes[newActiveIndex].Items.Count == 0)
            {
                int firstNonEmptyIndex = _listBoxes.FindIndex(lb => lb.Items.Count > 0);
                if (firstNonEmptyIndex >= 0)
                {
                    newActiveIndex = firstNonEmptyIndex;
                }
            }

            return newActiveIndex;
        }
        
        private void SetActiveColumn(int index, InitialFocus focus = InitialFocus.NextItem, bool scrollIntoView = true)
        {
            if (_listBoxes.Count == 0 || index < 0 || index >= _listBoxes.Count)
            {
                return;
            }

            int visibleIndex = _visibleListBoxes.IndexOf(_listBoxes[index]);

            if (visibleIndex < 0)
            {
                if (_visibleListBoxes.Count == 0)
                {
                    return;
                }

                visibleIndex = 0;
            }

            if (_activeColumnIndex != visibleIndex)
                ClearAppShortcut();
            _activeColumnIndex = visibleIndex;
            var currentListBox = _visibleListBoxes[_activeColumnIndex];

            foreach (var column in _desktopColumns)
            {
                bool active = column.ListBox == currentListBox;
                if (column.IsActive == active) continue;
                column.IsActive = active;
                column.Header.SetResourceReference(PanelBorder.BackgroundProperty, active ? "ActiveColumnBrush" : "ControlBackgroundBrush");
                if (active)
                {
                    column.ListBox.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "ActiveColumnBrush");
                    column.HeaderIndicator.SetResourceReference(PanelBorder.BackgroundProperty, "AccentBrush");
                }
                else
                {
                    column.ListBox.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
                    column.HeaderIndicator.ClearValue(PanelBorder.BackgroundProperty);
                }
            }
            UpdateWindowActionsButton();

            if (currentListBox.Items.Count > 0)
            {
                if (currentListBox.SelectedIndex == -1)
                {
                    if (focus == InitialFocus.PreviousItem)
                    {
                        currentListBox.SelectedIndex = currentListBox.Items.Count - 1;
                    }
                    else
                    {
                        currentListBox.SelectedIndex = 0;
                    }
                }
                if (scrollIntoView)
                    ScrollSelectedItemIntoView();
            }
        }

        private int FindNextVisibleColumnWithItems(int startIndex)
        {
            if (_visibleListBoxes.Count == 0)
            {
                return 0;
            }

            int safeStart = Math.Min(Math.Max(startIndex, 0), _visibleListBoxes.Count - 1);
            for (int offset = 0; offset < _visibleListBoxes.Count; offset++)
            {
                int candidateIndex = (safeStart + offset) % _visibleListBoxes.Count;
                if (_visibleListBoxes[candidateIndex].Items.Count > 0)
                {
                    return candidateIndex;
                }
            }

            return safeStart;
        }

        /// <summary>
        /// Configures the column layout and places the Switcheroo window in the center of the screen.
        /// The logic ensures the center column remains anchored to the middle of the screen.
        /// Note: This should only be called during/after loading data on initial show.
        /// </summary>
        private void CenterWindow()
        {
            CenterWindow(null);
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int X,
            int Y,
            int cx,
            int cy,
            uint uFlags);

        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOCOPYBITS = 0x0100;
        private const uint SWP_DEFERERASE = 0x2000;        

        /// <summary>
        /// Moves the window to the target monitor based on raw pixel coordinates. After this call,
        /// DPI-scaled coordinates will correctly target the right monitor.
        /// </summary>
        private void EnsureWindowIsOnCorrectMonitor(MonitorInfo monitor)
        {
            if (!IsVisible)
            {
                var hwnd = new WindowInteropHelper(this).EnsureHandle();
                SetWindowPos(hwnd, IntPtr.Zero, monitor.WorkArea.Left, monitor.WorkArea.Top, 0, 0, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOSIZE | SWP_NOCOPYBITS | SWP_DEFERERASE);
            }
        }

        /// <summary>
        /// Shares the panel width among the visible desktops.
        /// </summary>
        /// <returns>The total number of visible columns.</returns>
        private int ConfigureColumnLayout()
        {
            _visibleListBoxes.Clear();

            // Use the unfiltered desktop assignments so typing into search doesn't resize the columns.
            var occupied = Settings.Default.TwoColumnLayout ? _searchDesktopIds.Values.ToHashSet() : null;
            bool keepFirst = occupied != null && (occupied.Count == 0 ||
                occupied.Any(id => !_desktopColumns.Any(column => column.Desktop.Id == id)));
            foreach (var column in _desktopColumns)
            {
                bool visible = occupied == null || occupied.Contains(column.Desktop.Id) ||
                    (keepFirst && column == _desktopColumns[0]);
                column.ColumnDefinition.Width = visible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
                column.Panel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (visible)
                {
                    column.Panel.Margin = _visibleListBoxes.Count == 0 ? new Thickness(0) : new Thickness(8, 0, 0, 0);
                    _visibleListBoxes.Add(column.ListBox);
                }
            }

            return _visibleListBoxes.Count;
        }

        private void CenterWindow(MonitorInfo monitor)
        {
            if (monitor == null) throw new ArgumentNullException(nameof(monitor));

            EnsureWindowIsOnCorrectMonitor(monitor);
            
            double baseColumnWidth = Settings.Default.UserWidth > 0 ? Settings.Default.UserWidth : 250;
            double columnWidthInDips = Math.Max(100, baseColumnWidth / Math.Sqrt(monitor.DpiScale));

            // 1. Configure Grid Columns
            int numVisibleColumns = ConfigureColumnLayout();

            // 2. Calculate Width
            double workWidth = monitor.WpfWorkAreaWidth;
            double percent = Settings.Default.MaxPanelWidthPercent;
            double panelWidth = percent == 0
                ? Math.Min(Math.Max(numVisibleColumns * columnWidthInDips, 750), workWidth * 0.95)
                : Settings.CalculatePanelWidthLimit(workWidth, percent);
            // The transparent margin and window border are outside the visible panel.
            double finalWidth = panelWidth + Border.Margin.Left + Border.Margin.Right
                + BorderThickness.Left + BorderThickness.Right;
            
            // Apply Width
            if (Width != finalWidth)
                Width = finalWidth;
            
            // Transparent margins and the window border are outside the visible panel.
            double panelHeight = monitor.Height * 0.8 / monitor.DpiScale;
            double finalHeight = panelHeight + Border.Margin.Top + Border.Margin.Bottom
                + BorderThickness.Top + BorderThickness.Bottom;
            if (Height != finalHeight)
                Height = finalHeight;

            CalculateAndSetPosition(monitor, finalWidth, finalHeight);
        }

        private void CalculateAndSetPosition(MonitorInfo monitor, double widthInDips, double heightInDips)
        {
            // Convert DIPs to Pixels for monitor math
            double actualWidthInPixels = widthInDips * monitor.DpiScale;
            double actualHeightInPixels = heightInDips * monitor.DpiScale;

            // Horizontal Center
            double physicalCenterOfMonitorX = monitor.WorkArea.Left + (monitor.WorkAreaWidth / 2.0);
            double desiredLeftInPixels = physicalCenterOfMonitorX - (actualWidthInPixels / 2.0);
            
            // Vertical Center / Top Preferred
            // Prefer 256px from top, unless that pushes the window off bottom, or unless the window is so tall it looks better centered.
            // Simple logic: Min(Top+256, Centered)
            double centeredTop = monitor.WorkArea.Top + (monitor.WorkAreaHeight / 2.0) - (actualHeightInPixels / 2.0);
            double preferredTop = monitor.WorkArea.Top + 256;
            
            double desiredTopInPixels = Math.Min(preferredTop, centeredTop);
            
            // Clamp Y (ensure it doesn't go above top)
            desiredTopInPixels = Math.Max(monitor.WorkArea.Top, desiredTopInPixels);

            // Location = new Point(desiredLeftInPixels / monitor.DpiScale, desiredTopInPixels / monitor.DpiScale);
            Left = desiredLeftInPixels / monitor.DpiScale;
            Top = desiredTopInPixels / monitor.DpiScale;
        }

        /// <summary>
        /// Switches the window associated with the selected item.
        /// </summary>
        private void Switch(bool afterAltRelease = false, bool diagnoseAltRelease = false)
        {
            if (_visibleListBoxes.Count == 0 || _activeColumnIndex < 0 || _activeColumnIndex >= _visibleListBoxes.Count)
            {
                HideWindow();
                return;
            }

            var selected = _visibleListBoxes[_activeColumnIndex].SelectedItems.Cast<AppWindowViewModel>().ToArray();
            if (selected.Any(row => !row.IsOriginalWindowOpen))
            {
                RecoverSelection();
                return;
            }
            SwitchAndHide(() =>
            {
                foreach (var win in selected)
                    if (win.IsOriginalWindowOpen)
                        AltTabDiagnosticActivate(win.AppWindow, afterAltRelease || diagnoseAltRelease);
            }, afterAltRelease);
        }

        private void RecoverSelection()
        {
            // Enter makes the panel transparent before the key-up commits the selection.
            Opacity = 1;
            var list = _visibleListBoxes[_activeColumnIndex];
            var selectedHandle = GetSelectedWindowHandle();
            int index = HasSearchQuery ? _rankedMatches.FindIndex(row => row.HWnd == selectedHandle)
                : list.SelectedIndex;
            foreach (var stale in _unfilteredWindowList.Where(row => !row.IsOriginalWindowOpen).ToArray())
                RemoveWindowFromAllLists(stale);
            FocusSearch();
            if (HasSearchQuery)
            {
                FilterList(tb.Text);
                if (_rankedMatches.Count > 0)
                    SelectSearchResult(_rankedMatches[Math.Clamp(index, 0, _rankedMatches.Count - 1)]);
            }
            else
            {
                ConfigureColumnLayout();
                if (!list.HasItems)
                    list = _visibleListBoxes.FirstOrDefault(box => box.HasItems);
                if (list != null)
                {
                    list.SelectedIndex = Math.Clamp(index, 0, list.Items.Count - 1);
                    SetActiveColumn(_listBoxes.IndexOf(list));
                }
                UpdateSearchPresentation();
            }
            ShowBatchStatus("Window unavailable. Press F5 to refresh.", 0, 0);
        }

        private void SwitchAndHide(Action activate, bool afterAltRelease)
        {
            if (afterAltRelease && SystemWindow.ForegroundWindow.HWnd != new WindowInteropHelper(this).Handle)
            {
                // Dismissing a non-foreground panel can restore the source app; activate the selection afterwards.
                HideWindow(activate);
                return;
            }

            activate();
            HideWindow();
        }

        private DispatcherOperation _pendingHide;

        private void HideWindow(Action afterHide = null)
        {
            // Activating a target can also raise Deactivated. A second queued Hide
            // would dismiss the next Alt+Tab panel if it opens between the two.
            if (_pendingHide != null)
            {
                if (afterHide == null) return;
                _pendingHide.Abort();
            }
            _sameAppWindows = null;
            ShowJumpHints(false);
            ClearBatchStatus();
            StopWindowPreview();
            FilterPopup.IsOpen = false;
            if (_windowCloser != null)
            {
                _windowCloser.Dispose();
                _windowCloser = null;
            }

            CancelPendingAltRelease();
            _altTabAutoSwitch = false;
            _openedByAltTab = false;
            _suppressAltRelease = false;
            _enterCommitsWindow = false;
            _suppressEscapeRelease = false;
            HelpPopup.IsOpen = false;
            ClearAppShortcut();
            _rowWheelRemainder = _columnWheelRemainder = 0;
            _currentMonitor = null; // Clear cached monitor so it's detected fresh next time
            Opacity = 0;
            _pendingHide = Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                Hide();
                _pendingHide = null;
                afterHide?.Invoke();
            }));
        }

        #endregion

        /// =================================

        #region Right-click menu functions

        /// =================================
        /// <summary>
        /// Show Options dialog.
        /// </summary>
        private void Options()
        {
            if (_optionsWindow == null)
            {
                _optionsWindow = new OptionsWindow
                {
                    WindowStartupLocation = WindowStartupLocation.CenterScreen
                };
                _optionsWindow.Closed += (sender, args) => _optionsWindow = null;
                _optionsWindow.ShowDialog();
            }
            else
            {
                _optionsWindow.Activate();
            }
        }

        /// <summary>
        /// Show About dialog.
        /// </summary>
        private void About()
        {
            if (_aboutWindow == null)
            {
                _aboutWindow = new AboutWindow
                {
                    WindowStartupLocation = WindowStartupLocation.CenterScreen
                };
                _aboutWindow.Closed += (sender, args) => _aboutWindow = null;
                _aboutWindow.ShowDialog();
            }
            else
            {
                _aboutWindow.Activate();
            }
        }

        /// <summary>
        /// Quit Switcheroo
        /// </summary>
        private void Quit()
        {
            _hotkey.Dispose();
            Application.Current.Shutdown();
        }

        #endregion

        /// =================================

        #region Event Handlers

        /// =================================
        private void OnClose(object sender, System.ComponentModel.CancelEventArgs e)
        {
            e.Cancel = true;
            HideWindow();
        }

        private void MainWindow_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            // The actual key pressed, ignoring modifiers. This is important for system keys like Alt+Left.
            var key = (e.Key == Key.System) ? e.SystemKey : e.Key;

            if ((key == Key.P && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) ||
                (key == Key.F8 && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Alt))
            {
                e.Handled = true;
                if (e.IsRepeat) return;

                QuickPrivacy.IsChecked = !TitleFormatter.Anonymize;
                return;
            }

            // Alt+~ to rotate backwards through center and left columns
            if (Keyboard.Modifiers == ModifierKeys.Alt && key == Key.OemTilde)
            {
                e.Handled = true;

                // 1. Create a list of columns eligible for this specific cycle.
                var cycleableColumns = _visibleListBoxes.ToList();

                if (cycleableColumns.Count == 0)
                {
                    return; // Nothing to cycle through
                }

                // 2. Get the currently active ListBox and find its position in our special cycle list.
                var currentActiveListBox = _visibleListBoxes[_activeColumnIndex];
                int currentCycleIndex = cycleableColumns.IndexOf(currentActiveListBox);

                int nextCycleIndex;
                if (currentCycleIndex == -1)
                {
                    // 3a. If the active column was the pinned column (not in our list),
                    //     jump to the last column in the cycle (which is always the center column).
                    nextCycleIndex = cycleableColumns.Count - 1;
                }
                else
                {
                    // 3b. Otherwise, just cycle backward within the eligible columns.
                    nextCycleIndex = (currentCycleIndex - 1 + cycleableColumns.Count) % cycleableColumns.Count;
                }

                // 4. Get the target ListBox from our cycle list and activate it.
                var nextListBox = cycleableColumns[nextCycleIndex];
                SetActiveColumn(_listBoxes.IndexOf(nextListBox));

                return;
            }

            // Handle Left/Right arrow navigation. This allows navigation when the textbox isn't focused,
            // or at any time when the Alt key is held down.
            if (!tb.IsFocused || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            {
                if (key == Key.Left)
                {
                    e.Handled = true;
                    int nextIndex = _activeColumnIndex - 1;
                    if (nextIndex >= 0)
                    {
                        SetActiveColumn(_listBoxes.IndexOf(_visibleListBoxes[nextIndex]));
                    }
                    return;
                }

                if (key == Key.Right)
                {
                    e.Handled = true;
                    int nextIndex = _activeColumnIndex + 1;
                    if (nextIndex < _visibleListBoxes.Count)
                    {
                        SetActiveColumn(_listBoxes.IndexOf(_visibleListBoxes[nextIndex]));
                    }
                    return;
                }
            }
        }

        // When a listbox gets focus, make it the active column
        private void ListBox_GotFocus(object sender, RoutedEventArgs e)
        {
            var focusedListBox = sender as PerformanceListBox;
            if (focusedListBox != null)
            {
                int newIndex = _listBoxes.IndexOf(focusedListBox);
                if (newIndex != -1)
                {
                     SetActiveColumn(newIndex, InitialFocus.NextItem);
                }
            }
        }

        private void SearchBoxContainer_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left && !tb.IsEnabled && !WindowActionsButton.IsMouseOver)
            {
                FocusSearch();
                e.Handled = true;
            }
        }

        private void hotkey_HotkeyPressed(object sender, EventArgs e)
        {
            if (!Settings.Default.EnableHotKey)
            {
                return;
            }

            if (Visibility != Visibility.Visible)
            {
                _foregroundWindow = SystemWindow.ForegroundWindow;

                // Get the monitor where the mouse cursor is located
                var cursorMonitor = MonitorHelper.GetMonitorFromCursor();
                // Console.WriteLine($"[DEBUG] hotkey_HotkeyPressed: Got monitor with DPI={(cursorMonitor?.DpiScale.ToString("F2") ?? "null")}");

                LoadData(InitialFocus.NextItem, cursorMonitor);

                tb.IsEnabled = true;
                UpdateSearchPresentation();
                Show();
                Activate();
                Keyboard.Focus(tb);
                Opacity = 1;
            }
            else
            {
                HideWindow();
            }
        }

        private static bool IsTaskView(SystemWindow foreground)
        {
            // If the foreground window closes exactly when we query it, ManagedWinapi throws a Win32Exception.
            try
            {
                return foreground?.ClassName == "MultitaskingViewFrame";
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return false;
            }
        }

        private void AltTabPressed(object sender, AltTabHookEventArgs e)
        {
            if (!Settings.Default.AltTabHook)
            {
                // Ignore Alt+Tab presses if the hook is not activated by the user
                return;
            }

            var foreground = e.Foreground ?? SystemWindow.ForegroundWindow;
            if (e.Foreground == null && IsTaskView(foreground))
            {
                // If the Windows Task View is open, do not interfere with Alt+Tab
                return;
            }

            e.Handled = true;
            AltTabDiagnosticAccept(e);

            if (Visibility != Visibility.Visible)
            {
                _foregroundWindow = foreground;
                var cursorMonitor = MonitorHelper.GetMonitorFromCursor();
                RememberForeground(_foregroundWindow?.HWnd ?? IntPtr.Zero);
                LoadData(e.ShiftDown ? InitialFocus.PreviousItem : InitialFocus.NextItem, cursorMonitor);
                _openedByAltTab = true;
                tb.IsEnabled = true;
                ActivateAndFocusMainWindow();
                Keyboard.Focus(tb);

                if (Settings.Default.AutoSwitch && !e.CtrlDown)
                {
                    _altTabAutoSwitch = true;
                    tb.IsEnabled = false;
                    Keyboard.Focus(this);
                }
                UpdateSearchPresentation();
                Opacity = 1;
            }
            else
            {
                if (e.ShiftDown)
                {
                    PreviousItem();
                }
                else
                {
                    NextItem();
                }
            }
        }

        private void ActivateAndFocusMainWindow()
        {
            var thisWindow = new AppWindow(new WindowInteropHelper(this).Handle);
            // Preserve the legacy foreground nudge (VK 0, scan 0). VK_MENU skips it while the real Alt key is held.
            var activationKey = new KeyboardKey(System.Windows.Forms.Keys.None);
            activationKey.Press();
            try
            {
                Show();
                SystemWindow.ForegroundWindow = thisWindow;
                Activate();
            }
            finally
            {
                activationKey.Release();
            }
        }

        private void TextChanged(object sender, TextChangedEventArgs args)
        {
            if (!tb.IsEnabled) return;

            if (HasSearchQuery)
                FilterList(tb.Text);
            else if (_rankedQuery != null || tb.Text.Length == 0)
                LoadData(InitialFocus.NextItem);
            else
                UpdateSearchPresentation();
        }

        private void FilterList(string query)
        {
            var search = ParseCurrentQuery(query);
            bool edited = _rankedQuery != query;
            if (edited)
            {
                // Freeze tie-breakers for this query. Paging must not promote the last Tab selection.
                _rankedQuery = query;
                _queryRecency.Clear();
                foreach (var key in _recentForegroundWindows)
                    _queryRecency[key] = _queryRecency.Count;
                if (_visibleListBoxes.ElementAtOrDefault(_activeColumnIndex)?.SelectedItem is AppWindowViewModel previous)
                    _queryRecency.TryAdd((previous.HWnd, previous.OriginalProcessId), _queryRecency.Count);
                _resultLimit = Settings.Default.MaximumResultCountEnabled
                    ? Math.Max(1, Settings.Default.MaximumResultCount) : int.MaxValue;
            }
            var context = new WindowFilterContext<AppWindowViewModel>
            {
                RecentIndex = row => _queryRecency.GetValueOrDefault((row.HWnd, row.OriginalProcessId), int.MaxValue),
                Windows = search.HasFilters ? _unfilteredWindowList.Where(row => MatchesFilters(search, row)) : _unfilteredWindowList,
                GetForegroundWindowProcessTitle = GetForegroundProcessTitle
            };

            ShowJumpHints(false);
            _rankedMatches.Clear();
            if (string.IsNullOrWhiteSpace(search.Text))
            {
                // All text scores tie. Page by recency before reading any native titles.
                var rows = context.Windows.OrderBy(context.RecentIndex).ToList();
                _matchCount = rows.Count;
                foreach (var row in rows.Take(_resultLimit))
                {
                    _rankedMatches.Add(row);
                    row.FormattedTitle = row.WindowTitle;
                    row.FormattedProcessTitle = XamlHighlighter.Literal(row.ProcessTitle);
                }
            }
            else
            {
                var matches = new WindowFilterer().FilterPage(context, search.Text, _resultLimit, out _matchCount);
                var highlighter = new XamlHighlighter();
                foreach (var match in matches)
                {
                    var row = match.AppWindow;
                    _rankedMatches.Add(row);
                    IEnumerable<StringPart> parts = match.TitleParts;
                    if (row.WindowAlias != null)
                        parts = match.AliasParts.Append(new StringPart(" — ")).Concat(parts);
                    row.SetSearchTitle(highlighter.Highlight(parts));
                    row.FormattedProcessTitle = highlighter.Highlight(match.ProcessParts);
                }
            }
            int remaining = _matchCount - _resultLimit;
            ShowRemainingButton.Visibility = remaining > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (remaining > 0)
                ShowRemainingButton.Content = string.Format(UiStrings.Get("Show {0} more · Ctrl+End"), remaining);

            var desktopResults = _desktopColumns.ToDictionary(c => c.Desktop.Id, c => new List<AppWindowViewModel>());
            var unmatchedWindows = new List<AppWindowViewModel>();
            foreach (var row in _rankedMatches)
            {
                var handle = row.HWnd;
                if (!_searchDesktopIds.TryGetValue(handle, out var desktopId))
                {
                    desktopId = GetWindowDesktopId(handle);
                    _searchDesktopIds[handle] = desktopId;
                }
                if (desktopId.HasValue && desktopResults.TryGetValue(desktopId.Value, out var results))
                    results.Add(row);
                else
                    unmatchedWindows.Add(row);
            }

            if (unmatchedWindows.Count > 0 && _desktopColumns.Count > 0)
            {
                desktopResults[_desktopColumns[0].Desktop.Id].AddRange(unmatchedWindows);
            }

            foreach (var column in _desktopColumns)
            {
                column.DisplayOrder = desktopResults[column.Desktop.Id];
                RebindDesktopRows(column, PresentDesktopRows(column, searching: true));
            }

            if (Keyboard.Modifiers == ModifierKeys.Control)
                ShowJumpHints(true);
            if (_rankedMatches.Count != 0 && (edited || GetSelectedWindowHandle() == IntPtr.Zero))
                SelectSearchResult(_rankedMatches[0]);
            UpdateSearchPresentation();
        }

        private void SelectSearchResult(AppWindowViewModel row)
        {
            var list = _visibleListBoxes.FirstOrDefault(box => box.Items.Contains(row));
            if (list == null) return;
            if (list.SelectedItems.Count > 1)
                list.SelectedItems.Clear();
            list.SelectedItem = row;
            SetActiveColumn(_listBoxes.IndexOf(list));
        }

        private void ShowJumpHints(bool show)
        {
            for (int i = 0; i < Math.Min(10, _rankedMatches.Count); i++)
                _rankedMatches[i].SetJumpLabel(show ? $"Ctrl+{(i + 1) % 10}" : null);
        }

        private void JumpToRank(int digit)
        {
            int index = digit == 0 ? 9 : digit - 1;
            if (index >= _rankedMatches.Count) return;
            SwitchToRow(_rankedMatches[index]);
        }

        private bool CheckWindowTarget(AppWindowViewModel row)
        {
            if (row.IsOriginalWindowOpen) return true;
            AfterRowMenu(RecoverSelection);
            return false;
        }

        private void SwitchToRow(AppWindowViewModel row)
        {
            if (!CheckWindowTarget(row)) return;
            ClearAppShortcut();
            _altTabAutoSwitch = false;
            SelectSearchResult(row);
            SwitchAndHide(() => AltTabDiagnosticActivate(row.AppWindow, false), afterAltRelease: false);
        }

        private void ShowRemaining_Click(object sender, RoutedEventArgs e)
        {
            _resultLimit = int.MaxValue;
            FilterList(tb.Text);
            tb.Focus();
        }

        private void CycleSearchResult(int direction)
        {
            if (_rankedMatches.Count == 0) return;
            var handle = GetSelectedWindowHandle();
            int index = _rankedMatches.FindIndex(row => row.HWnd == handle);
            if (_matchCount > _rankedMatches.Count && (direction > 0 && index == _rankedMatches.Count - 1 ||
                direction < 0 && index == 0))
            {
                _resultLimit = direction < 0 ? int.MaxValue :
                    (int)Math.Min(_matchCount, (long)_resultLimit + Settings.Default.MaximumResultCount);
                FilterList(tb.Text);
                if (_rankedMatches.Count == 0) return;
                int updated = _rankedMatches.FindIndex(row => row.HWnd == handle);
                if (updated < 0)
                {
                    // The selected title stopped matching. Its successor now occupies the old rank.
                    int next = direction < 0 ? _rankedMatches.Count - 1 : index % _rankedMatches.Count;
                    SelectSearchResult(_rankedMatches[next]);
                    return;
                }
                index = updated;
            }
            SelectSearchResult(_rankedMatches[(index + direction + _rankedMatches.Count) % _rankedMatches.Count]);
        }

        private void UpdateSearchRank()
        {
            SearchRank.Visibility = HasSearchQuery ? Visibility.Visible : Visibility.Collapsed;
            if (HasSearchQuery)
            {
                var handle = GetSelectedWindowHandle();
                int rank = _rankedMatches.FindIndex(row => row.HWnd == handle) + 1;
                SearchRank.Text = $"{rank} / {_matchCount}";
            }
        }

        private void OnEnterPressed(object sender, ExecutedRoutedEventArgs e)
        {
            Switch();
            e.Handled = true;
        }

        private void ListBoxItem_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (IsAppGroupToggle(e.OriginalSource))
                return;
            // Double-click always switches
            Switch();
            e.Handled = true;
        }

        private void ListBoxItem_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (Settings.Default.SwitchOnSingleClick && !IsAppGroupToggle(e.OriginalSource))
            {
                // Only switch on a single click if the user is NOT holding down a modifier key
                // used for multi-selection. This allows Ctrl+Click and Shift+Click to work as expected.
                if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
                {
                    Switch();
                    e.Handled = true;
                }
            }
        }

        private void ListBoxItem_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            var listBoxItem = sender as System.Windows.Controls.ListBoxItem;
            if (listBoxItem?.Content is AppWindowViewModel window)
            {
                var contextMenu = listBoxItem.ContextMenu;
                if (contextMenu != null)
                {
                    contextMenu.ClearValue(System.Windows.Controls.ContextMenu.PlacementProperty);
                    PopulateWindowActions(contextMenu, window);
                }
            }
        }

        private async void ListBoxItem_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.MiddleButton == MouseButtonState.Pressed)
            {
                var middleClickAction = Settings.Default.MiddleClickAction;

                // 0 = Do nothing, 1 = Close item under cursor, 2 = Close highlighted item
                if (middleClickAction == 0)
                {
                    return; // Do nothing
                }

                AppWindowViewModel win = null;

                if (middleClickAction == 1)
                {
                    // Close the item under the mouse cursor
                    var listBoxItem = sender as System.Windows.Controls.ListBoxItem;
                    if (listBoxItem != null)
                    {
                        win = listBoxItem.Content as AppWindowViewModel;
                    }
                }
                else if (middleClickAction == 2)
                {
                    // Close the currently SELECTED/highlighted window
                    win = _visibleListBoxes[_activeColumnIndex].SelectedItem as AppWindowViewModel;
                }

                if (win != null)
                await RequestCloseAsync(new[] { win });

                e.Handled = true; // Prevent selecting the item under cursor
            }
        }

        /// <summary>
        /// Event handler for the CloseWindow command (e.g., Ctrl+W).
        /// Closes all currently selected windows in the active column.
        /// This operation will attempt to close all selected windows, even if some fail.
        /// </summary>
        private async void CloseWindow(object sender, ExecutedRoutedEventArgs e)
        {
            var currentListBox = _visibleListBoxes[_activeColumnIndex];
            if (currentListBox.SelectedItem == null)
            {
                e.Handled = true;
                return;
            }

            var windowsToClose = currentListBox.SelectedItems.Cast<AppWindowViewModel>().ToArray();
            await RequestCloseAsync(windowsToClose);
            e.Handled = true;
        }

        /// <summary>
        /// Event handler for the CloseColumn command (e.g., Alt+Shift+W).
        /// Closes all windows in the active desktop column.
        /// Always confirm this operation, even for a column with a single row.
        /// </summary>
        private async void CloseColumn(object sender, ExecutedRoutedEventArgs e)
        {
            var currentListBox = _visibleListBoxes[_activeColumnIndex];
            if (currentListBox.Items.Count > 0)
            {
                var windowsToClose = currentListBox.Items.Cast<AppWindowViewModel>().ToList();
                await RequestCloseAsync(windowsToClose, wholeColumn: true);
            }
            e.Handled = true;
        }

        /// <summary>
        /// The main worker method for closing one or more windows and intelligently updating the UI.
        /// </summary>
        /// <param name="windowsToClose">The collection of windows to attempt to close.</param>
        /// <param name="abortOnFailure">If true, the process will stop if any single window fails to close.</param>
        private async Task CloseWindowsAsync(IEnumerable<AppWindowViewModel> windowsToClose, bool abortOnFailure)
        {
            var closer = _windowCloser;
            if (closer == null) return;

            int fallbackIndex = 0;
            bool removed = false;
            foreach (var win in windowsToClose.ToList())
            {
                bool isClosed = await closer.TryCloseAsync(win);
                // Dismissal ends this batch even if another panel session has already started.
                if (closer != _windowCloser) return;
                if (isClosed)
                {
                    var active = _visibleListBoxes.ElementAtOrDefault(_activeColumnIndex);
                    if (active?.SelectedIndex >= 0)
                        fallbackIndex = active.SelectedIndex;
                    removed |= RemoveWindowFromAllLists(win);
                }
                else if (abortOnFailure)
                {
                    // Activating an unresponsive window would dismiss the panel and cancel the batch.
                    break;
                }
            }

            if (!removed) return;
            if (_unfilteredWindowList.Count == 0)
            {
                HideWindow();
                return;
            }

            // The user may have changed columns, selection or query during any await.
            var activeIndex = _activeColumnIndex;
            var activeList = _visibleListBoxes.ElementAtOrDefault(activeIndex);
            bool needsSelection = activeList?.SelectedItem == null;
            if (Settings.Default.TwoColumnLayout && _currentMonitor != null)
                CenterWindow(_currentMonitor);
            else
                ConfigureColumnLayout();

            if (_visibleListBoxes.Count == 0) { HideWindow(); return; } // Safeguard

            // The rank counter, Tab order and Ctrl shortcuts also depend on uncapped results.
            if (HasSearchQuery)
                FilterList(tb.Text);

            int newActiveVisibleIndex = _visibleListBoxes.IndexOf(activeList);
            if (newActiveVisibleIndex >= 0 && activeList.HasItems)
            {
                if (needsSelection)
                    activeList.SelectedIndex = Math.Min(fallbackIndex, activeList.Items.Count - 1);
            }
            else
            {
                newActiveVisibleIndex = FindNextVisibleColumnWithItems(activeIndex);
            }

            SetActiveColumn(_listBoxes.IndexOf(_visibleListBoxes[newActiveVisibleIndex]));
            UpdateSearchPresentation();
        }


        private void DismissWindow(object sender, ExecutedRoutedEventArgs e)
        {
            HideWindow();
            e.Handled = true;
        }

        /// <summary>
        /// Event handler for the StartExplorer command (Alt+E).
        /// Starts a new Windows Explorer instance.
        /// </summary>
        private void StartExplorer(object sender, ExecutedRoutedEventArgs e)
        {
            try
            {
                Process.Start("explorer.exe");
                HideWindow();
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format(UiStrings.Get("Failed to start Windows Explorer: {0}"), ex.Message), UiStrings.Get("Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            e.Handled = true;
        }

        /// <summary>
        /// Event handler for the StartNewInstance command (Alt+N).
        /// Starts a new instance of the currently selected process.
        /// </summary>
        private void StartNewInstance(object sender, ExecutedRoutedEventArgs e)
        {
            e.Handled = true;
            if (_visibleListBoxes.ElementAtOrDefault(_activeColumnIndex)?.SelectedItem is not AppWindowViewModel selectedWindow ||
                !CheckWindowTarget(selectedWindow))
                return;

            try
            {
                var executablePath = selectedWindow.AppWindow.ExecutablePath;
                bool exists = File.Exists(executablePath);
                if (!CheckWindowTarget(selectedWindow)) return;
                if (exists)
                {
                    Process.Start(executablePath);
                    HideWindow();
                }
                else
                {
                    MessageBox.Show(string.Format(UiStrings.Get("Unable to find executable path for {0}"), selectedWindow.ProcessTitle), UiStrings.Get("Error"), MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format(UiStrings.Get("Failed to start new instance of {0}: {1}"), selectedWindow.ProcessTitle, ex.Message), UiStrings.Get("Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private bool RemoveWindowFromAllLists(AppWindowViewModel closed)
        {
            // LoadData may have rebuilt every row while the close request was outstanding.
            var window = _unfilteredWindowList.Find(row =>
                row.HWnd == closed.HWnd && row.OriginalProcessId == closed.OriginalProcessId);
            if (window == null) return false;

            foreach (var column in _desktopColumns)
            {
                if (!column.DisplayOrder.Remove(window))
                    continue;
                if (Settings.Default.GroupAppWindows && !HasSearchQuery)
                    RebindDesktopRows(column, PresentDesktopRows(column, searching: false));
                else
                    column.Windows.Remove(window);
            }
            _unfilteredWindowList.Remove(window);
            WindowHandleToIconConverter.Forget(window);
            _sameAppWindows?.Remove(window.AppWindow);
            _searchDesktopIds.Remove(window.HWnd);
            return true;
        }

        private void ScrollListUp(object sender, ExecutedRoutedEventArgs e)
        {
            PreviousItem();
            e.Handled = true;
        }

        private void PreviousItem()
        {
            MoveSelection(-1, wrap: true);
        }

        private void ScrollListDown(object sender, ExecutedRoutedEventArgs e)
        {
            NextItem();
            e.Handled = true;
        }

        private void NextItem()
        {
            MoveSelection(1, wrap: true);
        }

        private void MoveSelection(int direction, bool wrap)
        {
            if (_activeColumnIndex < 0 || _activeColumnIndex >= _visibleListBoxes.Count)
                return;

            var currentListBox = _visibleListBoxes[_activeColumnIndex];
            int last = currentListBox.Items.Count - 1;
            if (last < 0)
                return;

            int next = currentListBox.SelectedIndex + direction;
            next = next < 0 ? (wrap ? last : 0)
                : next > last ? (wrap ? 0 : last)
                : next;
            if (next == currentListBox.SelectedIndex)
                return;

            ClearAppShortcut();
            currentListBox.SelectedIndex = next;
            ScrollSelectedItemIntoView();
        }

        private void ScrollSelectedItemIntoView()
        {
            if (_activeColumnIndex < 0 || _activeColumnIndex >= _visibleListBoxes.Count)
                return;

            var currentListBox = _visibleListBoxes[_activeColumnIndex];
            if (currentListBox.SelectedItem != null)
            {
                currentListBox.ScrollIntoView(currentListBox.SelectedItem);
            }
        }

        private bool IsSearchCommandBlocked => _rowContextMenu?.IsOpen == true || _confirmingShortcutReplacement ||
            _editingSavedSearch || HelpPopup.IsOpen;
        private bool IsWindowActionOpen => IsSearchCommandBlocked || FilterPopup.IsOpen;

        private void MainWindow_OnLostFocus(object sender, EventArgs e)
        {
            if (_confirmingShortcutReplacement || _editingSavedSearch)
                return;
            if (_rowContextMenu == null)
                HideWindow();
            else
                _deactivatedDuringRowMenu = true;
        }

        private void ContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            _rowContextMenu = (System.Windows.Controls.ContextMenu)sender;
            _deactivatedDuringRowMenu = false;
        }

        private void AfterRowMenu(Action action)
        {
            // Rebinding a collection can recycle the popup's placement row.
            if (_rowContextMenu != null)
                _pendingRowAction = action;
            else
                action();
        }

        private void ContextMenu_ToggleAppGroup(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.MenuItem { DataContext: AppWindowViewModel row })
                AfterRowMenu(() => ToggleAppGroup(row));
        }

        private void ContextMenu_Closed(object sender, RoutedEventArgs e)
        {
            if (!ReferenceEquals(sender, _rowContextMenu))
                return;

            // Wait for the popup to return focus and dispatch the menu command.
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (!ReferenceEquals(sender, _rowContextMenu) || _rowContextMenu.IsOpen)
                    return;

                _rowContextMenu = null;
                var action = _pendingRowAction;
                _pendingRowAction = null;
                action?.Invoke();

                if (_deactivatedDuringRowMenu && IsVisible && !IsActive)
                    HideWindow();
            }));
        }

        private void MainWindow_OnLoaded(object sender, RoutedEventArgs e)
        {
            DisableSystemMenu();
        }

        private void DisableSystemMenu()
        {
            var windowHandle = new WindowInteropHelper(this).Handle;
            var window = new SystemWindow(windowHandle);
            window.Style = window.Style & ~WindowStyleFlags.SYSMENU;
        }

        private void ShowStartupNotification()
        {
            // Build a message based on configured hotkeys
            var message = BuildActivationMessage();

            if (!string.IsNullOrEmpty(message))
            {
                try
                {
                    // Get logo path from exe directory
                    var logoPath = Path.Combine(AppContext.BaseDirectory, "logo_toast.png");

                    // Toast notifications don't work with network/UNC paths
                    // Check if we're running from a network path and copy to temp if needed
                    var logoUri = new Uri(logoPath);
                    if (logoUri.IsUnc || !logoUri.IsFile)
                    {
                        // Running from network path, copy to local temp folder
                        var tempLogoPath = Path.Combine(Path.GetTempPath(), "switcheroo_toast_logo.png");

                        if (!File.Exists(tempLogoPath) && File.Exists(logoPath))
                        {
                            File.Copy(logoPath, tempLogoPath, overwrite: true);
                        }

                        logoPath = tempLogoPath;
                    }

                    // Build the toast notification
                    var builder = new ToastContentBuilder()
                        .AddText(UiStrings.Get("Switcheroo++ Started"))
                        .AddText(message)
                        .SetToastDuration(ToastDuration.Short);

                    // Add the logo if it exists
                    if (File.Exists(logoPath))
                    {
                        builder.AddAppLogoOverride(new Uri(logoPath), ToastGenericAppLogoCrop.Default);
                    }

                    // Show silently
                    builder.AddAudio(new ToastAudio() { Silent = true });
                    builder.Show();
                }
                catch (Exception ex)
                {
                    // Fallback to balloon tip if toast notifications fail
                    Console.WriteLine($"Toast notification failed: {ex.Message}");
                    _notifyIcon.BalloonTipTitle = UiStrings.Get("Switcheroo Started");
                    _notifyIcon.BalloonTipText = message;
                    _notifyIcon.BalloonTipIcon = System.Windows.Forms.ToolTipIcon.None;
                    _notifyIcon.ShowBalloonTip(1000);
                }
            }
        }

        private string BuildActivationMessage()
        {
            var hasCustomHotkey = Settings.Default.EnableHotKey;
            var hasAltTab = Settings.Default.AltTabHook;

            if (!hasCustomHotkey && !hasAltTab)
            {
                return UiStrings.Get("No activation shortcuts configured. Use Options to configure.");
            }

            var parts = new List<string>();

            if (hasAltTab)
            {
                parts.Add("Alt+Tab");
            }

            if (hasCustomHotkey)
            {
                var hotkeyString = FormatHotkey();
                if (!string.IsNullOrEmpty(hotkeyString))
                {
                    parts.Add(hotkeyString);
                }
            }

            if (parts.Count == 0)
            {
                return string.Empty;
            }
            return string.Format(UiStrings.Get("Press {0} to activate"), string.Join(UiStrings.Get(" or "), parts));
        }

        private string FormatHotkey()
        {
            var shortcutText = new StringBuilder();

            if (Settings.Default.Ctrl)
            {
                shortcutText.Append("Ctrl+");
            }

            if (Settings.Default.Shift)
            {
                shortcutText.Append("Shift+");
            }

            if (Settings.Default.Alt)
            {
                shortcutText.Append("Alt+");
            }

            if (Settings.Default.WindowsKey)
            {
                shortcutText.Append("Win+");
            }

            var keyCode = (System.Windows.Forms.Keys)Settings.Default.HotKey;
            var keyString = KeyboardHelper.CodeToString((uint)keyCode).ToUpper().Trim();

            if (string.IsNullOrEmpty(keyString))
            {
                keyString = new System.Windows.Forms.KeysConverter().ConvertToString(keyCode);
            }

            // Handle special case for Escape key
            if (keyString == "\u001B")
            {
                keyString = "Escape";
            }

            shortcutText.Append(keyString);
            return shortcutText.ToString();
        }

        private void ContextMenu_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.Enter or Key.Escape or Key.Space)
                return; // Leave submenu navigation to WPF.
            var contextMenu = sender as System.Windows.Controls.ContextMenu;
            if (contextMenu != null)
            {
                // Close the context menu and let the event bubble to the main window
                // where the existing keyboard handlers will process it
                contextMenu.IsOpen = false;
                e.Handled = false; // Let it bubble
            }
        }

        private void ContextMenu_Switch(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.MenuItem { DataContext: AppWindowViewModel row })
                AfterRowMenu(() => SwitchToRow(row));
        }

        private void ContextMenu_Close(object sender, RoutedEventArgs e)
        {
            var menuItem = sender as System.Windows.Controls.MenuItem;
            if (menuItem?.DataContext is AppWindowViewModel window)
                AfterRowMenu(async () => await RequestCloseAsync(new[] { window }));
        }

        private void ContextMenu_PinUnpin(object sender, RoutedEventArgs e)
        {
            var menuItem = sender as System.Windows.Controls.MenuItem;
            if (!(menuItem?.DataContext is AppWindowViewModel window))
                return;

            AfterRowMenu(() => ToggleApplicationPin(window));
        }

        private void ToggleApplicationPin(AppWindowViewModel window)
        {
            string processTitle = window.ProcessTitle?.Trim();
            if (string.IsNullOrEmpty(processTitle))
                return;

            var portable = Settings.Default.Properties[nameof(Settings.PinnedProcesses)].Provider as PortableSettingsProvider;
            if (portable?.WriteBlockReason is string blocked)
            {
                ReportPinSaveFailure(blocked);
                return;
            }

            var previous = Settings.Default.PinnedProcesses;
            var pinnedProcesses = new StringCollection();
            if (previous != null)
                pinnedProcesses.AddRange(previous.Cast<string>().ToArray());

            bool MatchesProcess(string name) => StringComparer.OrdinalIgnoreCase.Equals(name?.Trim(), processTitle);
            var matches = pinnedProcesses.Cast<string>().Where(MatchesProcess).ToArray();
            bool isPinned = matches.Length == 0;
            if (isPinned)
                pinnedProcesses.Add(processTitle.ToLowerInvariant());
            else
                foreach (var name in matches)
                    pinnedProcesses.Remove(name);

            Settings.Default.PinnedProcesses = pinnedProcesses;
            Settings.Default.Save();
            if (portable?.LastSaveError is string error)
            {
                Settings.Default.PinnedProcesses = previous;
                ReportPinSaveFailure(error);
                return;
            }

            foreach (var item in _unfilteredWindowList)
            {
                if (MatchesProcess(item.ProcessTitle))
                {
                    item.AppPinned = isPinned;
                    item.IsPinned = isPinned || item.WindowPinned;
                }
            }

            if (HasSearchQuery)
                FilterList(tb.Text);
            else
                foreach (var column in _desktopColumns)
                    RebindDesktopRows(column, PresentDesktopRows(column, searching: false));
            ScrollSelectedItemIntoView();
        }

        private void ReportPinSaveFailure(string message)
        {
            _notifyIcon?.ShowBalloonTip(6000, UiStrings.Get("Could not change pinned applications"), message, ToolTipIcon.Warning);
        }

        private static void RebindDesktopRows(DesktopColumn column, AppWindowViewModel[] rows)
        {
            if (column.Windows.SequenceEqual(rows))
                return;

            var list = column.ListBox;
            var remaining = new HashSet<AppWindowViewModel>(rows);
            var scroll = GetScrollViewer(list);
            var offset = scroll?.VerticalOffset ?? 0;

            // Filter and reorder the existing items, keeping the containers and selection of survivors.
            var items = column.Windows;
            for (int i = items.Count - 1; i >= 0; i--)
                if (!remaining.Contains(items[i]))
                    items.RemoveAt(i);
            for (int i = 0; i < rows.Length; i++)
            {
                if (i < items.Count && items[i] == rows[i])
                    continue;
                int old = items.IndexOf(rows[i]);
                if (old >= 0)
                    items.Move(old, i);
                else
                    items.Insert(i, rows[i]);
            }
            scroll?.ScrollToVerticalOffset(offset);
        }

        private static void RefreshDesktopRows(DesktopColumn column, AppWindowViewModel[] rows)
        {
            // A window enumeration creates fresh view models. Replace the data in existing
            // slots rather than tearing down the whole list and rebuilding every row template.
            var items = column.Windows;
            column.ListBox.SelectedItems.Clear();
            // Align a surviving suffix before replacing data so a new first row doesn't shift every binding.
            if (Math.Abs(items.Count - rows.Length) == 1)
            {
                int shared = 0;
                while (shared < Math.Min(items.Count, rows.Length) &&
                    items[items.Count - shared - 1].HWnd == rows[rows.Length - shared - 1].HWnd)
                    shared++;
                if (items.Count > rows.Length)
                    items.RemoveAt(rows.Length - shared);
                else
                {
                    int added = items.Count - shared;
                    items.Insert(added, rows[added]);
                }
            }
            while (items.Count > rows.Length)
                items.RemoveAt(items.Count - 1);
            for (int i = 0; i < rows.Length; i++)
            {
                if (i < items.Count)
                {
                    if (items[i] == rows[i]) continue;
                    items[i] = rows[i];
                }
                else
                    items.Add(rows[i]);
            }
        }

        private void ContextMenu_CopyWindowTitle(object sender, RoutedEventArgs e)
        {
            var menuItem = sender as System.Windows.Controls.MenuItem;
            if (menuItem?.DataContext is AppWindowViewModel window && CheckWindowTarget(window))
            {
                try
                {
                    var title = window.WindowTitle;
                    if (CheckWindowTarget(window))
                        System.Windows.Clipboard.SetText(title);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(string.Format(UiStrings.Get("Failed to copy to clipboard: {0}"), ex.Message), UiStrings.Get("Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void ContextMenu_OpenFileLocation(object sender, RoutedEventArgs e)
        {
            var menuItem = sender as System.Windows.Controls.MenuItem;
            if (menuItem?.DataContext is AppWindowViewModel window && CheckWindowTarget(window))
            {
                try
                {
                    string executablePath = window.AppWindow.ExecutablePath;
                    bool exists = File.Exists(executablePath);
                    if (!CheckWindowTarget(window)) return;
                    if (exists)
                    {
                        Process.Start("explorer.exe", $"/select,\"{executablePath}\"");
                    }
                    else
                    {
                        MessageBox.Show(UiStrings.Get("Unable to determine the executable path for this window."), UiStrings.Get("Error"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(string.Format(UiStrings.Get("Failed to open file location: {0}"), ex.Message), UiStrings.Get("Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void RefreshHighlights()
        {
            if (_unfilteredWindowList == null) return;

            // Iterate existing view models and re-evaluate rules only
            foreach (var vm in _unfilteredWindowList)
            {
                // Re-match against the updated rules list
                var rule = _highlightService.FindMatch(vm.ProcessTitle);
                
                // Update the properties (Brush/Marker) on the ViewModel
                // Since these properties raise INotifyPropertyChanged, the UI updates instantly
                vm.ApplyHighlight(rule);
            }
        }

        private bool TryGetHighlightProcess(AppWindowViewModel row, out string processName)
        {
            processName = null;
            if (!CheckWindowTarget(row)) return false;
            processName = row.ProcessTitle?.Trim();
            return CheckWindowTarget(row);
        }

        private void ContextMenu_HighlightConfigure(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: AppWindowViewModel window } ||
                !TryGetHighlightProcess(window, out var processName))
                return;

            EnsureHighlightConfigWindow();
            if (!string.IsNullOrEmpty(processName))
            {
                var rule = _highlightService.FindMatch(processName);
                if (rule != null)
                    _highlightConfigWindow.SelectRule(rule);
                else
                    _highlightConfigWindow.StartNewRule(processName);
            }

            if (_rowContextMenu != null)
                _rowContextMenu.IsOpen = false;
            HideWindow();
            _highlightConfigWindow.Show();
            _highlightConfigWindow.Activate();
        }

        private void ContextMenu_Highlight_Change(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button button &&
                HighlightPalette.Find(button.Tag) is { } preset &&
                (button.DataContext as AppWindowViewModel ?? _rowContextMenu?.DataContext as AppWindowViewModel) is { } window)
            {
                if (TryGetHighlightProcess(window, out var processName))
                    _highlightService.ToggleProcessHighlight(processName, preset);
                if (_rowContextMenu != null)
                    _rowContextMenu.IsOpen = false;
            }
        }

        private void EnsureHighlightConfigWindow()
        {
            if (_highlightConfigWindow == null || !_highlightConfigWindow.IsLoaded)
            {
                _highlightConfigWindow = new HighlightConfigWindow(_highlightService);
                _highlightConfigWindow.Closed += (s, e) => _highlightConfigWindow = null;
            }
        }

        #endregion

        private enum InitialFocus
        {
            NextItem,
            PreviousItem
        }
    }

    public class HighlightStateConverter : System.Windows.Data.IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            if (values.Length < 3 || HighlightPalette.Find(values[0]) is not { } preset)
                return false;

            return preset.Color is { } color
                ? values[1] is SolidColorBrush brush && brush.Color == Color.FromArgb(0x40, color.R, color.G, color.B)
                : values[2] is string marker && marker == preset.Marker;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, System.Globalization.CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
