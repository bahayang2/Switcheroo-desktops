using System;
using System.Configuration;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Switcheroo.Properties;

namespace Switcheroo
{
    public partial class MainWindow
    {
        private void Header_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            bool narrow = e.NewSize.Width < 320;
            DockPanel.SetDock(HeaderActions, narrow ? Dock.Bottom : Dock.Right);
            HeaderActions.Margin = narrow ? new Thickness(0, 4, 0, 0) : new Thickness();
            var labels = e.NewSize.Width >= 640 ? Visibility.Visible : Visibility.Collapsed;
            AutoSwitchLabel.Visibility = GroupWindowsLabel.Visibility = PrivacyLabel.Visibility = labels;
        }

        private void RefreshQuickSettingsAccess()
        {
            QuickPrivacy.IsChecked = TitleFormatter.Anonymize;
            string blocked = ShortcutSettingsProvider?.WriteBlockReason;
            QuickSettings.IsEnabled = blocked == null;
            QuickSettings.ToolTip = blocked;
        }

        private void QuickSetting_MouseDown(object sender, MouseButtonEventArgs e)
        {
            // Disarm on press, not Click: Alt may be released before the mouse button.
            DisarmQuickSettingGesture();
        }

        private void QuickTheme_Click(object sender, RoutedEventArgs e)
        {
            DisarmQuickSettingGesture();
            var settings = Settings.Default;
            var previous = settings.Theme;
            var provider = ShortcutSettingsProvider;
            string error = provider?.WriteBlockReason;
            if (error == null)
            {
                settings.Theme = (Theme.IsUsingDarkTheme() ? Theme.Mode.Light : Theme.Mode.Dark).ToString();
                try
                {
                    settings.Save();
                    error = provider?.LastSaveError;
                }
                catch (Exception ex) when (PortableSettingsProvider.IsSettingsError(ex) || ex is ConfigurationErrorsException)
                {
                    error = ex.Message;
                }
                if (error == null)
                    Theme.Apply();
                else
                    settings.Theme = previous;
            }
            if (error != null)
                NotifyWindowActionFailure(UiStrings.Get("Could not save theme"), error);
            if (tb.IsEnabled && InputManager.Current.MostRecentInputDevice is MouseDevice)
                Keyboard.Focus(tb);
        }

        private void DisarmQuickSettingGesture()
        {
            if (_altTabAutoSwitch || _shortcutAttempted || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            {
                FocusSearch();
                _suppressAltRelease = true;
            }
        }

        private void QuickPrivacy_Changed(object sender, RoutedEventArgs e)
        {
            bool hide = QuickPrivacy.IsChecked == true;
            if (hide == TitleFormatter.Anonymize) return;
            DisarmQuickSettingGesture();
            TitleFormatter.Anonymize = hide;
            ResetSavedSearchesForPrivacy();
            UpdateWindowPreview();
            TitleFormatter.FormatTitlesForDisplay(_unfilteredWindowList);
            if (HasSearchQuery)
                TextChanged(tb, null);
            if (tb.IsEnabled && InputManager.Current.MostRecentInputDevice is MouseDevice)
                Keyboard.Focus(tb);
        }

        private void QuickSetting_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsInitialized) return;
            var button = (ToggleButton)sender;
            var settings = Settings.Default;
            bool release = button == QuickAutoSwitch;
            string name = release ? nameof(Settings.AutoSwitch) : nameof(Settings.GroupAppWindows);
            bool previous = (bool)settings[name];
            bool requested = button.IsChecked == true;
            if (requested == previous) return; // Options, reload or rollback updated the binding.

            DisarmQuickSettingGesture();
            var provider = ShortcutSettingsProvider;
            string error = provider?.WriteBlockReason;
            if (error == null && (!release || settings.AltTabHook))
            {
                settings[name] = requested;
                try
                {
                    settings.Save();
                    error = provider?.LastSaveError;
                }
                catch (Exception ex) when (PortableSettingsProvider.IsSettingsError(ex) || ex is ConfigurationErrorsException)
                {
                    error = ex.Message;
                }
                if (error != null)
                    settings[name] = previous;
                else if (!release)
                    ApplyQuickGrouping();
            }
            // Restore the displayed value even if the toggle was rejected before the setting changed.
            button.GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateTarget();
            if (error != null)
            {
                RefreshQuickSettingsAccess();
                NotifyWindowActionFailure(UiStrings.Get("Could not save quick setting"), error);
            }
            if (tb.IsEnabled && InputManager.Current.MostRecentInputDevice is MouseDevice)
                Keyboard.Focus(tb);
        }

        private void ApplyQuickGrouping()
        {
            _expandedAppGroups.Clear();
            if (HasSearchQuery)
                return; // Search results stay flat; clearing the query applies the new preference.

            ClearAppShortcut();
            foreach (var column in _desktopColumns)
            {
                var selected = column.ListBox.SelectedItem as AppWindowViewModel;
                RebindDesktopRows(column, PresentDesktopRows(column, searching: false));
                // The selected member may now be hidden behind its app's representative.
                if (selected != null && column.ListBox.SelectedItem == null)
                    column.ListBox.SelectedItem = column.Windows.FirstOrDefault(row =>
                        selected.AppKey != null && AppShortcuts.AppComparer.Equals(row.AppKey, selected.AppKey));
            }
            ScrollSelectedItemIntoView();
        }
    }
}
