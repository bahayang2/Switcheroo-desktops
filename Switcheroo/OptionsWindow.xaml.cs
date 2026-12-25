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
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Interop;
using ManagedWinapi;
using Switcheroo.Core;
using Switcheroo.Properties;
using Application = System.Windows.Application;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MessageBox = System.Windows.MessageBox;
using MouseWheelEventArgs = System.Windows.Input.MouseWheelEventArgs;

namespace Switcheroo
{
    internal sealed class ShortcutScrollViewer : System.Windows.Controls.ScrollViewer
    {
        // Request only the minimum in the unbounded page; the star row grants any spare height.
        protected override Size MeasureOverride(Size constraint) =>
            base.MeasureOverride(new Size(constraint.Width, Math.Min(constraint.Height, MinHeight)));
    }

    public partial class OptionsWindow : Window
    {
        private readonly HotKey _hotkey;
        private readonly PortableSettingsProvider _portableSettings;
        private HotkeyViewModel _hotkeyViewModel;
        private static readonly string[] EditableSettings =
        {
            nameof(Settings.HotKey), nameof(Settings.WindowsKey), nameof(Settings.Alt), nameof(Settings.Ctrl),
            nameof(Settings.Shift), nameof(Settings.EnableHotKey), nameof(Settings.AltTabHook),
            nameof(Settings.EnableSameAppHotKey), nameof(Settings.SameAppHotKey),
            nameof(Settings.AutoSwitch), nameof(Settings.SwitchOnSingleClick), nameof(Settings.MiddleClickAction),
            nameof(Settings.MaximumResultCountEnabled), nameof(Settings.MaximumResultCount), nameof(Settings.RunAsAdmin),
            nameof(Settings.NumberOfAppColumns), nameof(Settings.UserWidth), nameof(Settings.MaxPanelWidthPercent),
            nameof(Settings.TwoColumnLayout), nameof(Settings.MarkersOnLeft), nameof(Settings.MarkerIconGap), nameof(Settings.Theme),
            nameof(Settings.AppShortcutProcesses), nameof(Settings.GroupAppWindows), nameof(Settings.UiLanguage),
            nameof(Settings.WindowPreviewEnabled), nameof(Settings.WindowPreviewDelay), nameof(Settings.WindowPreviewWidth)
        };

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        public OptionsWindow()
        {
            InitializeComponent();
            if (MonitorHelper.GetMonitorFromCursor() is { } monitor)
            {
                MaxHeight = monitor.WpfWorkAreaHeight;
                MaxWidth = monitor.WpfWorkAreaWidth;
            }
            _portableSettings = Settings.Default.Properties[nameof(Settings.PinnedProcesses)].Provider as PortableSettingsProvider;

            // Show what's already selected     
            _hotkey = (HotKey) Application.Current.Properties["hotkey"];

            try
            {
                _hotkey.LoadSettings();
            }
            catch (HotkeyAlreadyInUseException)
            {
            }

            _hotkeyViewModel = new HotkeyViewModel
            {
                KeyCode = KeyInterop.KeyFromVirtualKey((int) _hotkey.KeyCode),
                Alt = _hotkey.Alt,
                Ctrl = _hotkey.Ctrl,
                Windows = _hotkey.WindowsKey,
                Shift = _hotkey.Shift
            };

            HotKeyCheckBox.IsChecked = Settings.Default.EnableHotKey;
            HotkeyPreview.Text = _hotkeyViewModel.ToString();
            HotkeyPreview.IsEnabled = Settings.Default.EnableHotKey;
            SameAppCheckBox.IsChecked = Settings.Default.EnableSameAppHotKey;
            SameAppKeyPicker.ItemsSource = Enum.GetValues<Keys>().Distinct().Where(Settings.IsSameAppKey)
                .OrderByDescending(key => key == Keys.Oemtilde)
                .Select(key => new
                {
                    Code = (int)key,
                    Label = new HotkeyViewModel { Alt = true, KeyCode = KeyInterop.KeyFromVirtualKey((int)key) }.ToString()
                }).ToArray();
            SameAppKeyPicker.SelectedValue = Settings.Default.SameAppHotKey;
            if (SameAppKeyPicker.SelectedIndex < 0)
                SameAppKeyPicker.SelectedIndex = 0;
            AltTabCheckBox.IsChecked = Settings.Default.AltTabHook;
            AutoSwitch.IsChecked = Settings.Default.AutoSwitch;
            AutoSwitch.IsEnabled = Settings.Default.AltTabHook;
            SwitchOnSingleClickCheckBox.IsChecked = Settings.Default.SwitchOnSingleClick;
            MiddleClickActionComboBox.SelectedIndex = Settings.Default.MiddleClickAction;
            MaxResultsCheckBox.IsChecked = Settings.Default.MaximumResultCountEnabled;
            MaxResultsBox.Text = Settings.Default.MaximumResultCount.ToString();
            MaxResultsBox.IsEnabled = Settings.Default.MaximumResultCountEnabled;
            RunAsAdministrator.IsChecked = Settings.Default.RunAsAdmin;
            NumberOfAppColumnsComboBox.SelectedIndex = Settings.Default.NumberOfAppColumns;
            ColumnWidth.Text = Settings.Default.UserWidth.ToString();
            var widthPercent = Settings.Default.MaxPanelWidthPercent;
            if (!Settings.IsPanelWidthPercentValid(widthPercent))
                widthPercent = Settings.DefaultMaxPanelWidthPercent;
            MaxPanelWidthBox.Text = widthPercent == Settings.DefaultMaxPanelWidthPercent
                ? widthPercent.ToString("0.##")
                : widthPercent.ToString("R");
            TwoColumnLayoutCheckBox.IsChecked = Settings.Default.TwoColumnLayout;
            GroupAppWindowsCheckBox.IsChecked = Settings.Default.GroupAppWindows;
            WindowPreviewCheckBox.IsChecked = Settings.Default.WindowPreviewEnabled;
            PreviewDelayBox.ItemsSource = new[] { 100, 250, 500, 750, 1000, 1500, 2000 };
            PreviewDelayBox.SelectedItem = Settings.Default.WindowPreviewDelay;
            if (PreviewDelayBox.SelectedIndex < 0) PreviewDelayBox.SelectedItem = 250;
            PreviewWidthBox.ItemsSource = new[] { 200, 240, 320, 400, 480, 640 };
            PreviewWidthBox.SelectedItem = Settings.Default.WindowPreviewWidth;
            if (PreviewWidthBox.SelectedIndex < 0) PreviewWidthBox.SelectedItem = 320;
            MarkersOnLeftCheckBox.IsChecked = Settings.Default.MarkersOnLeft;
            int gap = Settings.Default.MarkerIconGap;
            MarkerIconGapBox.Text = (MarkerGapToMarginConverter.IsValidGap(gap)
                ? gap : MarkerGapToMarginConverter.DefaultGap).ToString();

            // Set the theme combobox based on current setting
            var currentTheme = Settings.Default.Theme;
            foreach (System.Windows.Controls.ComboBoxItem item in ThemeComboBox.Items)
            {
                if (item.Tag.ToString() == currentTheme)
                {
                    ThemeComboBox.SelectedItem = item;
                    break;
                }
            }
            LanguageComboBox.SelectedValue = Settings.Default.UiLanguage == "zh-TW" ? "zh-TW" : "en";
            UiStrings.Changed += UpdateLanguage;
            Closed += (_, _) =>
            {
                UiStrings.Changed -= UpdateLanguage;
                UiStrings.Apply(Settings.Default.UiLanguage);
            };
            RefreshPortableSettingsControls();
            UpdateLanguage(null, EventArgs.Empty);
        }

        private void Language_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (LanguageComboBox.SelectedValue is string language)
                UiStrings.Apply(language);
        }

        private void UpdateLanguage(object sender, EventArgs e)
        {
            SameAppCheckBox.Content = UiStrings.Get("Cycle windows of the active app");
            SameAppHelp.Text = UiStrings.Get("Hold left Alt to cycle. Add Shift to go back.");
            MarkerIconGapHelp.Text = string.Format(
                UiStrings.Get("0–{0} px (default: {1}). Applies only when markers come before the icon."),
                MarkerGapToMarginConverter.MaximumGap, MarkerGapToMarginConverter.DefaultGap);
            RefreshPortableSettingsText();
            foreach (var app in AppShortcutRows.Items.OfType<ShortcutRow>().FirstOrDefault()?.Apps ?? Array.Empty<ShortcutApp>())
                app.RefreshName();
        }

        private void RefreshPortableSettingsControls()
        {
            if (_portableSettings == null)
                return;
            BackupTab.Visibility = Visibility.Visible;
            var recovery = _portableSettings.RecoveryNotice;
            var blocked = _portableSettings.WriteBlockReason;
            Ok.IsEnabled = ControlOptions.IsEnabled = AppearanceOptions.IsEnabled = AdvancedOptions.IsEnabled =
                AppShortcutOptions.IsEnabled = blocked == null;
            if (blocked != null)
                OptionsTabs.SelectedItem = BackupTab;
            ImportSettingsButton.IsEnabled = blocked == null || recovery != null;
            RestoreSettingsButton.IsEnabled = _portableSettings.CanRestoreBackup;
            RestoreSettingsUnavailable.Visibility = RestoreSettingsButton.IsEnabled || (blocked != null && recovery == null)
                ? Visibility.Collapsed : Visibility.Visible;
            SettingsReadOnly.Visibility = blocked == null ? Visibility.Collapsed : Visibility.Visible;
            RefreshPortableSettingsText();
        }

        private void RefreshPortableSettingsText()
        {
            if (_portableSettings == null)
                return;
            var status = string.Join(" ", new[] { _portableSettings.RecoveryNotice, _portableSettings.WriteBlockReason }
                .Where(text => !string.IsNullOrEmpty(text)).Select(UiStrings.Get));
            bool statusChanged = PortableSettingsStatus.Text != status;
            PortableSettingsStatus.Text = status;
            PortableSettingsStatus.Visibility = status.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (statusChanged && PortableSettingsStatus.IsVisible && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                UIElementAutomationPeer.CreatePeerForElement(PortableSettingsStatus)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        private void ExportSettings_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                FileName = "Switcheroo-export.settings",
                Filter = UiStrings.Get("Switcheroo settings (*.settings)|*.settings"),
                DefaultExt = ".settings",
                OverwritePrompt = false
            };
            if (dialog.ShowDialog(this) == true)
                RunSettingsAction("Export settings", () => _portableSettings.ExportSettings(dialog.FileName),
                    "Settings exported. Export uses a new file and never overwrites an existing file.");
        }

        private void ImportSettings_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = UiStrings.Get("Switcheroo settings (*.settings)|*.settings|All files (*.*)|*.*"),
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) == true &&
                ConfirmSettingsReplacement("Import settings", "Replace saved settings with the selected file?"))
                RunSettingsAction("Import settings", () => _portableSettings.ImportSettings(dialog.FileName),
                    "Settings imported. Restart Switcheroo to apply them.");
        }

        private void RestoreSettings_Click(object sender, RoutedEventArgs e)
        {
            if (ConfirmSettingsReplacement("Restore settings", "Replace saved settings with the last good backup?"))
                RunSettingsAction("Restore settings", _portableSettings.RestoreBackup,
                    "Backup restored. Restart Switcheroo to apply it.");
        }

        private bool ConfirmSettingsReplacement(string title, string question)
        {
            return MessageBox.Show(this, UiStrings.Get(question) + "\n\n" + UiStrings.Get(
                "Unsaved Options changes are not included. The current Run as Administrator setting is kept. Restart Switcheroo to apply the replacement."),
                UiStrings.Get(title), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        private void RunSettingsAction(string title, Action action, string success)
        {
            try
            {
                action();
                RefreshPortableSettingsControls();
                MessageBox.Show(this, UiStrings.Get(success), UiStrings.Get(title), MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) when (PortableSettingsProvider.IsSettingsError(ex))
            {
                MessageBox.Show(this, UiStrings.Get(ex.Message), UiStrings.Get(title), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            UpdateWindowChrome();
        }

        private void UpdateWindowChrome()
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int useImmersiveDarkMode = Theme.IsUsingDarkTheme() ? 1 : 0;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useImmersiveDarkMode, sizeof(int));
            }
            catch
            {
                // DWM API might not be available on older Windows versions
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void AppShortcutOptions_Loaded(object sender, RoutedEventArgs e)
        {
            if (AppShortcutRows.ItemsSource == null)
                RefreshShortcutApps_Click(sender, e);
        }

        private string[] GetShortcutDraft()
        {
            var slots = AppShortcuts.Read(Settings.Default.AppShortcutProcesses);
            foreach (var row in AppShortcutRows.Items.OfType<ShortcutRow>())
                slots[row.Digit] = row.SelectedApp.Key;
            return slots;
        }

        private void RefreshShortcutApps_Click(object sender, RoutedEventArgs e)
        {
            var selectedSlot = ShortcutKeyPicker.SelectedValue as int?;
            var slots = GetShortcutDraft();
            var apps = new Dictionary<string, ShortcutApp>(AppShortcuts.AppComparer);
            var unassigned = new ShortcutApp(string.Empty, null, IntPtr.Zero);
            foreach (var window in new WindowFinder().GetWindows())
            {
                if (AppShortcuts.GetAppKey(window) is not { } key || apps.ContainsKey(key) ||
                    window.ProcessId == Environment.ProcessId)
                    continue;
                apps.Add(key, new ShortcutApp(key, GetShortcutAppName(window, key), window.HWnd));
            }
            foreach (var key in slots.Where(key => !string.IsNullOrEmpty(key)))
                apps.TryAdd(key, new ShortcutApp(key, null, IntPtr.Zero));

            var choices = apps.Values.OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
                .Prepend(unassigned).ToArray();
            var rows = AppShortcuts.DisplaySlots
                .Select(digit => new ShortcutRow(digit, choices,
                    string.IsNullOrEmpty(slots[digit]) ? unassigned : apps[slots[digit]])).ToArray();
            foreach (var row in rows)
            {
                row.PropertyChanged += (_, _) =>
                {
                    if (row.SelectedApp == unassigned)
                        return;
                    foreach (var previous in rows.Where(previous => previous != row && previous.SelectedApp == row.SelectedApp))
                        previous.SelectedApp = unassigned;
                };
            }
            AppShortcutRows.ItemsSource = rows;
            ShortcutKeyPicker.ItemsSource = rows;
            ShortcutKeyPicker.SelectedValue = selectedSlot ?? rows[0].Digit;
        }

        private void ShortcutKeyPicker_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // This picker selects a shortcut key, not the text produced by the active input method.
            var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if (Keyboard.Modifiers == ModifierKeys.None && AppShortcuts.GetSlot(key) is int slot)
            {
                ShortcutKeyPicker.SelectedValue = slot;
                e.Handled = true;
            }
            else if (key == Key.Enter && !ShortcutKeyPicker.IsDropDownOpen)
            {
                e.Handled = true;
                FocusShortcutAssignment();
            }
        }

        private void JumpShortcut_Click(object sender, RoutedEventArgs e) => FocusShortcutAssignment();

        private void ShortcutAppPicker_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Delete || Keyboard.Modifiers != ModifierKeys.None ||
                sender is not System.Windows.Controls.ComboBox { IsDropDownOpen: false } picker)
                return;

            e.Handled = true;
            // The item can still own keyboard focus just after its popup closes.
            picker.Focus();
            picker.SelectedIndex = 0; // Not assigned is always first.
        }

        private void FocusShortcutAssignment()
        {
            if (ShortcutKeyPicker.SelectedItem is not ShortcutRow row)
                return;

            AppShortcutRows.UpdateLayout();
            if (AppShortcutRows.ItemContainerGenerator.ContainerFromItem(row) is not System.Windows.Controls.ContentPresenter container)
                return;

            container.ApplyTemplate();
            if (container.ContentTemplate?.FindName("ShortcutAppPicker", container) is not System.Windows.Controls.ComboBox picker)
                return;

            picker.BringIntoView();
            picker.Focus();
        }

        private void ShortcutListScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            bool atEdge = e.Delta > 0 ? ShortcutListScroll.VerticalOffset <= 0
                : ShortcutListScroll.VerticalOffset >= ShortcutListScroll.ScrollableHeight;
            if (!atEdge || ShortcutPageScroll.ScrollableHeight <= 0)
                return;

            e.Handled = true;
            ShortcutPageScroll.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = Mouse.MouseWheelEvent
            });
        }

        private static string GetShortcutAppName(AppWindow window, string key)
        {
            try
            {
                var path = window.ExecutablePath;
                if (AppShortcuts.AppComparer.Equals(Path.GetFileNameWithoutExtension(path), key) &&
                    FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() is { Length: > 0 } description &&
                    !AppShortcuts.AppComparer.Equals(description, key))
                    return $"{description} ({key})";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or Win32Exception)
            {
                // The process can exit or its executable can be inaccessible.
            }
            return key;
        }

        private sealed class ShortcutApp(string key, string name, IntPtr handle) : INotifyPropertyChanged
        {
            public string Key { get; } = key;
            public IntPtr Handle { get; } = handle;
            public string Name => Key.Length == 0 ? UiStrings.Get("Not assigned")
                : Handle != IntPtr.Zero ? name : string.Format(UiStrings.Get("{0} (not open)"), Key);

            public void RefreshName() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
            public event PropertyChangedEventHandler PropertyChanged;
        }

        private sealed class ShortcutRow(int digit, ShortcutApp[] apps, ShortcutApp selected) : INotifyPropertyChanged
        {
            public int Digit { get; } = digit;
            public string Label => AppShortcuts.GetLabel(Digit);
            public ShortcutApp[] Apps { get; } = apps;
            private ShortcutApp _selected = selected;
            public ShortcutApp SelectedApp
            {
                get => _selected;
                set
                {
                    if (value == null || value == _selected)
                        return;
                    _selected = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedApp)));
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        private void FocusAppearanceField(System.Windows.Controls.TextBox field)
        {
            AppearanceTab.IsSelected = true;
            UpdateLayout();
            field.BringIntoView();
            field.Focus();
            field.SelectAll();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (_portableSettings?.WriteBlockReason != null)
                return;

            double widthPercent;
            if (!double.TryParse(MaxPanelWidthBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture,
                    out widthPercent) || !Settings.IsPanelWidthPercentValid(widthPercent))
            {
                MessageBox.Show(this, UiStrings.Get("Enter a panel width between 20 and 100 percent, or 0 for automatic width."),
                    UiStrings.Get("Invalid panel width"), MessageBoxButton.OK, MessageBoxImage.Warning);
                FocusAppearanceField(MaxPanelWidthBox);
                return;
            }

            // Keep the displayed two-thirds default exact when saving it unchanged.
            if (widthPercent == 66.67)
                widthPercent = Settings.DefaultMaxPanelWidthPercent;

            bool markersOnLeft = MarkersOnLeftCheckBox.IsChecked == true;
            bool validGap = int.TryParse(MarkerIconGapBox.Text, out int gap) &&
                            MarkerGapToMarginConverter.IsValidGap(gap);
            if (markersOnLeft && !validGap)
            {
                MessageBox.Show(this, string.Format(UiStrings.Get("Enter a marker-to-icon gap from 0 to {0} px."),
                    MarkerGapToMarginConverter.MaximumGap),
                    UiStrings.Get("Invalid marker-to-icon gap"), MessageBoxButton.OK, MessageBoxImage.Warning);
                FocusAppearanceField(MarkerIconGapBox);
                return;
            }

            bool enableHotkey = HotKeyCheckBox.IsChecked.GetValueOrDefault();
            if (enableHotkey && _hotkeyViewModel.KeyCode == Key.None)
            {
                ControlsTab.IsSelected = true;
                MessageBox.Show(this, UiStrings.Get("No shortcut key has been selected. Please select a key or disable the shortcut."),
                    UiStrings.Get("Invalid shortcut"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            bool enableSameApp = SameAppCheckBox.IsChecked == true;
            int sameAppKey = (int)SameAppKeyPicker.SelectedValue;
            if (enableSameApp && enableHotkey && _hotkeyViewModel.Alt && !_hotkeyViewModel.Ctrl &&
                !_hotkeyViewModel.Windows && KeyInterop.VirtualKeyFromKey(_hotkeyViewModel.KeyCode) == sameAppKey)
            {
                ControlsTab.IsSelected = true;
                MessageBox.Show(this, UiStrings.Get("The same-app shortcut and its Shift variant must differ from the activation shortcut."),
                    UiStrings.Get("Invalid shortcut"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Register the new shortcut before saving (it could already be in use).
            // Roll back every editable property and the registration if persistence fails.
            var previous = EditableSettings.ToDictionary(name => name, name => Settings.Default[name]);
            try
            {
                _hotkey.Enabled = false;

                if (enableSameApp && !Switcheroo.AltTabHook.SameAppKeyAvailable((Keys)sameAppKey))
                {
                    RestoreHotkey();
                    ControlsTab.IsSelected = true;
                    MessageBox.Show(this, UiStrings.Get("Another program uses the same-app shortcut or its Shift variant. Choose another key or disable it."),
                        UiStrings.Get("Shortcut already in use"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (enableHotkey)
                {
                    // Change the active hotkey
                    _hotkey.Alt = _hotkeyViewModel.Alt;
                    _hotkey.Shift = _hotkeyViewModel.Shift;
                    _hotkey.Ctrl = _hotkeyViewModel.Ctrl;
                    _hotkey.WindowsKey = _hotkeyViewModel.Windows;
                    _hotkey.KeyCode = (Keys) KeyInterop.VirtualKeyFromKey(_hotkeyViewModel.KeyCode);
                    _hotkey.Enabled = true;
                    Settings.Default.HotKey = (int)_hotkey.KeyCode;
                    Settings.Default.WindowsKey = _hotkey.WindowsKey;
                    Settings.Default.Alt = _hotkey.Alt;
                    Settings.Default.Ctrl = _hotkey.Ctrl;
                    Settings.Default.Shift = _hotkey.Shift;
                }
            }
            catch (HotkeyAlreadyInUseException)
            {
                RestoreHotkey();
                ControlsTab.IsSelected = true;
                var boxText = UiStrings.Get("Sorry! The selected shortcut for activating Switcheroo is in use by another program. Please choose another.");
                MessageBox.Show(boxText, UiStrings.Get("Shortcut already in use"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!AltTabCheckBox.IsChecked.GetValueOrDefault() && !HotKeyCheckBox.IsChecked.GetValueOrDefault())
            {
                MessageBox.Show(UiStrings.Get("Both activation methods for Switcheroo have been disabled. Switcheroo won't open."),
                    UiStrings.Get("No activation method selected"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            Settings.Default.EnableHotKey = HotKeyCheckBox.IsChecked.GetValueOrDefault();
            Settings.Default.EnableSameAppHotKey = enableSameApp;
            Settings.Default.SameAppHotKey = sameAppKey;
            Settings.Default.AltTabHook = AltTabCheckBox.IsChecked.GetValueOrDefault();
            Settings.Default.AutoSwitch = AutoSwitch.IsChecked.GetValueOrDefault();
            Settings.Default.SwitchOnSingleClick = SwitchOnSingleClickCheckBox.IsChecked.GetValueOrDefault();
            Settings.Default.MiddleClickAction = MiddleClickActionComboBox.SelectedIndex;
            Settings.Default.MaximumResultCountEnabled = MaxResultsCheckBox.IsChecked.GetValueOrDefault();
            int maxResults;
            if (int.TryParse(MaxResultsBox.Text, out maxResults))
            {
                Settings.Default.MaximumResultCount = maxResults;
            }
            Settings.Default.RunAsAdmin = RunAsAdministrator.IsChecked.GetValueOrDefault();
            Settings.Default.NumberOfAppColumns = NumberOfAppColumnsComboBox.SelectedIndex;
            double columnWidth;
            if (double.TryParse(ColumnWidth.Text, out columnWidth))
            {
                Settings.Default.UserWidth = columnWidth;
            }
            Settings.Default.MaxPanelWidthPercent = widthPercent;
            Settings.Default.TwoColumnLayout = TwoColumnLayoutCheckBox.IsChecked == true;
            Settings.Default.GroupAppWindows = GroupAppWindowsCheckBox.IsChecked == true;
            Settings.Default.WindowPreviewEnabled = WindowPreviewCheckBox.IsChecked == true;
            Settings.Default.WindowPreviewDelay = (int)PreviewDelayBox.SelectedItem;
            Settings.Default.WindowPreviewWidth = (int)PreviewWidthBox.SelectedItem;
            Settings.Default.MarkersOnLeft = markersOnLeft;
            Settings.Default.UiLanguage = (string)LanguageComboBox.SelectedValue ?? "en";
            // Switching sides does not reset a valid custom gap.
            if (validGap)
                Settings.Default.MarkerIconGap = gap;

            // Save theme setting
            if (ThemeComboBox.SelectedItem is System.Windows.Controls.ComboBoxItem selectedTheme)
            {
                Settings.Default.Theme = selectedTheme.Tag.ToString();
            }

            var shortcuts = GetShortcutDraft();
            if (!AppShortcuts.Read(Settings.Default.AppShortcutProcesses).Select(key => key ?? string.Empty)
                    .SequenceEqual(shortcuts.Select(key => key ?? string.Empty), AppShortcuts.AppComparer))
            {
                var values = new StringCollection();
                values.AddRange(shortcuts.Select(key => key ?? string.Empty).ToArray());
                Settings.Default.AppShortcutProcesses = values;
            }

            string saveError;
            try
            {
                Settings.Default.Save();
                saveError = _portableSettings?.LastSaveError;
            }
            catch (Exception ex) when (PortableSettingsProvider.IsSettingsError(ex) || ex is System.Configuration.ConfigurationErrorsException)
            {
                saveError = ex.Message;
            }
            if (saveError != null)
            {
                foreach (var setting in previous)
                    Settings.Default[setting.Key] = setting.Value;
                RestoreHotkey();
                MessageBox.Show(this, UiStrings.Get(saveError), UiStrings.Get("Could not save settings"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                RefreshPortableSettingsControls();
                return;
            }

            if (!Equals(previous[nameof(Settings.Theme)], Settings.Default.Theme))
                Theme.Apply();
            Close();
        }

        private void RestoreHotkey()
        {
            _hotkey.Enabled = false;
            _hotkey.LoadSettings();
            try
            {
                _hotkey.Enabled = Settings.Default.EnableHotKey;
            }
            catch (HotkeyAlreadyInUseException)
            {
                MessageBox.Show(this, UiStrings.Get("The previous shortcut could not be registered again because another program is using it."),
                    UiStrings.Get("Shortcut already in use"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void HotkeyPreview_OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            // The text box grabs all input
            e.Handled = true;

            // Fetch the actual shortcut key
            var key = (e.Key == Key.System ? e.SystemKey : e.Key);

            // Backspace and Delete clear the current hotkey
            // They can't be used as hotkeys
            if (key == Key.Back || key == Key.Delete)
            {
                _hotkeyViewModel = new HotkeyViewModel();
                HotkeyPreview.Text = string.Empty;
                return;
            }

            // Ignore modifier keys
            if (key == Key.LeftShift || key == Key.RightShift
                || key == Key.LeftCtrl || key == Key.RightCtrl
                || key == Key.LeftAlt || key == Key.RightAlt
                || key == Key.LWin || key == Key.RWin)
            {
                return;
            }

            var previewHotkeyModel = new HotkeyViewModel();
            previewHotkeyModel.Ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            previewHotkeyModel.Shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            previewHotkeyModel.Alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;

            var winLKey = new KeyboardKey(Keys.LWin);
            var winRKey = new KeyboardKey(Keys.RWin);
            previewHotkeyModel.Windows = (winLKey.State & 0x8000) == 0x8000 || (winRKey.State & 0x8000) == 0x8000;
            previewHotkeyModel.KeyCode = key;

            var previewText = previewHotkeyModel.ToString();

            // Jump to the next element if the user presses only the Tab key
            if (previewText == "Tab")
            {
                ((UIElement) sender).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                return;
            }

            HotkeyPreview.Text = previewText;
            _hotkeyViewModel = previewHotkeyModel;
        }

        private class HotkeyViewModel
        {
            public Key KeyCode { get; set; }
            public bool Shift { get; set; }
            public bool Alt { get; set; }
            public bool Ctrl { get; set; }
            public bool Windows { get; set; }

            public override string ToString()
            {
                var shortcutText = new StringBuilder();

                if (Ctrl)
                {
                    shortcutText.Append("Ctrl + ");
                }

                if (Shift)
                {
                    shortcutText.Append("Shift + ");
                }

                if (Alt)
                {
                    shortcutText.Append("Alt + ");
                }

                if (Windows)
                {
                    shortcutText.Append("Win + ");
                }

                var keyString =
                    KeyboardHelper.CodeToString((uint) KeyInterop.VirtualKeyFromKey(KeyCode)).ToUpper().Trim();
                if (keyString.Length == 0)
                {
                    keyString = new KeysConverter().ConvertToString(KeyCode);
                }

                // If the user presses "Escape" then show "Escape" :)
                if (keyString == "\u001B")
                {
                    keyString = "Escape";
                }

                shortcutText.Append(keyString);
                return shortcutText.ToString();
            }
        }

        private void HotkeyPreview_OnGotFocus(object sender, RoutedEventArgs e)
        {
            // Disable the current hotkey while the hotkey field is active
            _hotkey.Enabled = false;
        }

        private void HotkeyPreview_OnLostFocus(object sender, RoutedEventArgs e)
        {
            try
            {
                _hotkey.Enabled = Settings.Default.EnableHotKey;
            }
            catch (HotkeyAlreadyInUseException)
            {
                // It is alright if the hotkey can't be reactivated
            }
        }

        private void AltTabCheckBox_OnChecked(object sender, RoutedEventArgs e)
        {
            AutoSwitch.IsEnabled = true;
        }

        private void AltTabCheckBox_OnUnchecked(object sender, RoutedEventArgs e)
        {
            AutoSwitch.IsEnabled = false;
            AutoSwitch.IsChecked = false;
        }

        private void HotKeyCheckBox_Checked(object sender, RoutedEventArgs e)
        {
            HotkeyPreview.IsEnabled = true;
        }

        private void HotKeyCheckBox_OnUnchecked(object sender, RoutedEventArgs e)
        {
            HotkeyPreview.IsEnabled = false;
        }

        private void MaxResultsCheckBox_Checked(object sender, RoutedEventArgs e)
        {
            MaxResultsBox.IsEnabled = true;
        }

        private void MaxResultsCheckBox_Unchecked(object sender, RoutedEventArgs e)
        {
            MaxResultsBox.IsEnabled = false;
        }

        private void NumberValidationTextBox(object sender, System.Windows.Input.TextCompositionEventArgs e)
        {
            System.Text.RegularExpressions.Regex regex = new System.Text.RegularExpressions.Regex("[^0-9]+");
            e.Handled = regex.IsMatch(e.Text);
        }

    }
}
