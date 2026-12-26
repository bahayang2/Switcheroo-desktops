using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Configuration;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Switcheroo.Core;
using Switcheroo.Core.Highlighting;
using Switcheroo.Highlighting;
using Switcheroo.Properties;
using MessageBox = System.Windows.MessageBox;
using ToolTipIcon = System.Windows.Forms.ToolTipIcon;

namespace Switcheroo
{
    public partial class MainWindow
    {
        private readonly HashSet<(Guid Desktop, string App)> _expandedAppGroups = new();
        private bool _confirmingShortcutReplacement;
        private bool _suppressEscapeRelease;

        private bool HasSearchQuery => tb.IsEnabled && !string.IsNullOrWhiteSpace(tb.Text);
        private bool HasAltSearchAssignment =>
            AppShortcuts.GetSlot(Key.S) is int slot && (HasWindowShortcut(slot) || AppShortcuts.Read(Settings.Default.AppShortcutProcesses)[slot] != null);

        private void FocusSearch()
        {
            CancelPendingAltRelease();
            _suppressAltRelease = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
            _altTabAutoSwitch = false;
            ClearAppShortcut();
            HelpPopup.IsOpen = false;
            tb.IsEnabled = true;
            Keyboard.Focus(tb);
            UpdateSearchPresentation();
        }

        private void RefreshSearchChrome()
        {
            SearchPlaceholder.Text = UiStrings.Get(tb.IsEnabled ? "Search windows"
                : HasAltSearchAssignment ? "Press F3 to search" : "Press Alt+S to search");
            SearchPlaceholder.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateSearchPresentation()
        {
            RefreshSearchChrome();
            UpdateFilterControls();
            bool emptySearch = HasSearchQuery && !_visibleListBoxes.Any(list => list.HasItems);
            EmptySearchState.Visibility = emptySearch ? Visibility.Visible : Visibility.Collapsed;
            ColumnsGrid.Visibility = emptySearch ? Visibility.Hidden : Visibility.Visible;
            UpdateWindowActionsButton();
        }

        private void ClearSearch_Click(object sender, RoutedEventArgs e)
        {
            FocusSearch();
            tb.Clear();
            FilterPopup.IsOpen = false;
        }

        private void ClearKeywords_Click(object sender, RoutedEventArgs e) => EditKeywords(select: false);

        private void EditKeywords(bool select)
        {
            FocusSearch();
            var query = ParseCurrentQuery(tb.Text);
            // One contiguous selection lets native editing and IME replace interleaved terms.
            string prefix = string.Concat(query.Filters.Select(filter => filter.Token + " "));
            string keywords = select ? query.Text : "";
            tb.Text = prefix + keywords;
            tb.Select(prefix.Length, keywords.Length);
            FilterPopup.IsOpen = false;
        }

        private void ToggleHelp()
        {
            bool opening = !HelpPopup.IsOpen;
            if (!tb.IsEnabled || !opening)
                FocusSearch();
            HelpPopup.IsOpen = opening;
        }

        private void ShowHelp_Click(object sender, RoutedEventArgs e) => ToggleHelp();

        private void UpdateWindowActionsButton()
        {
            WindowActionsButton.IsEnabled = GetSelectedWindowHandle() != IntPtr.Zero;
            UpdateSearchRank();
            UpdateWindowPreview();
        }

        private void WindowActions_Click(object sender, RoutedEventArgs e) => OpenSelectedWindowActions();

        private bool OpenSelectedWindowActions()
        {
            if (GetSelectedWindowHandle() == IntPtr.Zero)
                return false;

            var list = _visibleListBoxes[_activeColumnIndex];
            if (list.SelectedItem is not AppWindowViewModel row)
                return false;
            if (list.ItemContainerGenerator.ContainerFromItem(row) == null)
            {
                list.ScrollIntoView(row);
                list.UpdateLayout();
            }
            if (list.ItemContainerGenerator.ContainerFromItem(row) is not ListBoxItem { ContextMenu: { } menu } container)
                return false;

            if (!tb.IsEnabled)
                FocusSearch();
            HelpPopup.IsOpen = false;
            PopulateWindowActions(menu, row);
            menu.PlacementTarget = container;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
            return true;
        }

        private AppWindowViewModel[] PresentDesktopRows(DesktopColumn column, bool searching)
        {
            // Every cycle member must remain selectable, including after a close or pin.
            if (_sameAppWindows != null)
                return column.DisplayOrder.ToArray();
            var rows = searching ? column.DisplayOrder.ToArray()
                : column.DisplayOrder.OrderByDescending(row => row.IsPinned).ToArray();
            foreach (var row in rows)
                row.AppGroupLabel = null;
            if (!Settings.Default.GroupAppWindows || searching)
                return rows;

            var groups = rows.Where(row => !row.WindowPinned && row.AppKey != null).ToLookup(row => row.AppKey, AppShortcuts.AppComparer);
            var emitted = new HashSet<string>(AppShortcuts.AppComparer);
            var ranks = _recentForegroundWindows.Select((window, index) => (window, index))
                .ToDictionary(entry => entry.window, entry => entry.index);
            var result = new List<AppWindowViewModel>(rows.Length);
            foreach (var row in rows)
            {
                if (row.WindowPinned || row.AppKey == null)
                {
                    result.Add(row);
                    continue;
                }
                if (!emitted.Add(row.AppKey))
                    continue;

                var members = groups[row.AppKey].OrderBy(member =>
                    ranks.TryGetValue((member.HWnd, member.AppWindow.ProcessId), out int rank) ? rank : int.MaxValue).ToArray();
                bool expanded = _expandedAppGroups.Contains(GroupKey(column, row));
                if (members.Length > 1)
                    members[0].AppGroupLabel = $"{(expanded ? "▾" : "▸")} {members.Length}";
                result.Add(members[0]);
                if (expanded)
                    result.AddRange(members.Skip(1));
            }
            return result.ToArray();
        }

        private static (Guid, string) GroupKey(DesktopColumn column, AppWindowViewModel row) =>
            (column.Desktop.Id, row.AppKey.ToUpperInvariant());

        private DesktopColumn ExpandGroupFor(AppWindowViewModel row)
        {
            if (!Settings.Default.GroupAppWindows || HasSearchQuery || row.AppKey == null)
                return null;
            var column = _desktopColumns.Find(item => item.DisplayOrder.Contains(row));
            if (column == null || column.Windows.Contains(row))
                return null;

            _expandedAppGroups.Add(GroupKey(column, row));
            RebindDesktopRows(column, PresentDesktopRows(column, searching: false));
            return column;
        }

        private void ToggleSelectedAppGroup()
        {
            if (GetSelectedWindowHandle() == IntPtr.Zero) return;
            var list = _visibleListBoxes[_activeColumnIndex];
            if (list.SelectedItems.Count != 1 || list.SelectedItem is not AppWindowViewModel { WindowPinned: false } member)
                return;

            var representative = list.Items.OfType<AppWindowViewModel>().FirstOrDefault(row =>
                row.AppGroupLabel != null && AppShortcuts.AppComparer.Equals(row.AppKey, member.AppKey));
            if (representative == null) return;
            list.SelectedItem = representative;
            ToggleAppGroup(representative);
        }

        private void ToggleAppGroup(AppWindowViewModel row)
        {
            if (row?.AppGroupLabel == null || HasSearchQuery)
                return;
            var column = _desktopColumns.Find(item => item.Windows.Contains(row));
            if (column == null)
                return;

            var key = GroupKey(column, row);
            if (!_expandedAppGroups.Remove(key))
                _expandedAppGroups.Add(key);
            RebindDesktopRows(column, PresentDesktopRows(column, searching: false));
            if (column.ListBox.SelectedItem == null)
                column.ListBox.SelectedItem = row;
            SetActiveColumn(_listBoxes.IndexOf(column.ListBox));
        }

        private void AppGroupToggle_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: AppWindowViewModel row })
                ToggleAppGroup(row);
            e.Handled = true;
        }

        private static bool IsAppGroupToggle(object eventSource)
        {
            for (var current = eventSource as DependencyObject; current != null && current is not ListBoxItem;
                current = current is FrameworkContentElement content ? content.Parent :
                    current is Visual ? VisualTreeHelper.GetParent(current) : null)
                if (current is Button { Name: "AppGroupToggle" or "AppFilterButton" or "MonitorFilterButton" })
                    return true;
            return false;
        }

        private void PopulateWindowActions(ContextMenu menu, AppWindowViewModel row)
        {
            PopulateBatchActions(menu, row);
            foreach (var item in menu.Items.OfType<MenuItem>())
            {
                switch (item.Tag as string)
                {
                    case "PinUnpin":
                        item.Header = UiStrings.Get(row.AppPinned ? "Unpin application" : "Pin application");
                        item.IsEnabled = !string.IsNullOrWhiteSpace(row.ProcessTitle);
                        break;
                    case "PinWindow":
                        item.Header = UiStrings.Get(row.WindowPinned ? "Unpin this window" : "Pin this window");
                        break;
                    case "Alias":
                        item.IsEnabled = !TitleFormatter.Anonymize;
                        break;
                    case "WindowShortcut": PopulateWindowShortcuts(item, row); break;
                    case "AppShortcuts": PopulateShortcutSlots(item, row); break;
                    case "MoveDesktop": PopulateMoveDestinations(item, row); break;
                    case "BringHere":
                        var rows = ActionRows(row);
                        item.CommandParameter = rows;
                        item.Header = rows.Length == 1 ? UiStrings.Get("Bring here")
                            : string.Format(UiStrings.Get("Bring {0} windows here"), rows.Length);
                        break;
                    case "ToggleAppGroup":
                        item.Visibility = row.AppGroupLabel == null ? Visibility.Collapsed : Visibility.Visible;
                        item.Header = UiStrings.Get(row.AppGroupLabel?.StartsWith('▾') == true ? "Collapse app windows" : "Expand app windows");
                        break;
                }
            }
        }

        private PortableSettingsProvider ShortcutSettingsProvider =>
            Settings.Default.Properties[nameof(Settings.AppShortcutProcesses)].Provider as PortableSettingsProvider;

        private void PopulateShortcutSlots(MenuItem parent, AppWindowViewModel row)
        {
            parent.Items.Clear();
            var key = row.AppKey;
            parent.IsEnabled = key != null && ShortcutSettingsProvider?.WriteBlockReason == null;
            if (!parent.IsEnabled)
                return;

            var slots = AppShortcuts.Read(Settings.Default.AppShortcutProcesses);
            int bound = Array.FindIndex(slots, app => AppShortcuts.AppComparer.Equals(app, key));
            foreach (int slot in AppShortcuts.DisplaySlots)
            {
                string label = AppShortcuts.GetLabel(slot);
                var item = new MenuItem
                {
                    Header = string.Format(UiStrings.Get("{0} — {1}"), label, slots[slot] ??
                        UiStrings.Get(HasWindowShortcut(slot) ? "Assigned to a window" : "Available")),
                    IsCheckable = slot == bound,
                    IsChecked = slot == bound,
                    IsEnabled = slot != bound && !HasWindowShortcut(slot),
                    ToolTip = slot == AppShortcuts.GetSlot(Key.S)
                        ? UiStrings.Get("Assigning Alt+S makes it an app shortcut in Alt+Tab. F3 always opens search.")
                        : null
                };
                item.Click += (_, _) => AfterRowMenu(() => SetAppShortcut(key, slot, ConfirmShortcutReplacement));
                parent.Items.Add(item);
            }
            var clear = new MenuItem { Header = UiStrings.Get("Clear this app's shortcut"), IsEnabled = bound >= 0 };
            clear.Click += (_, _) => AfterRowMenu(() => SetAppShortcut(key, null));
            parent.Items.Add(new Separator());
            parent.Items.Add(clear);
        }

        private bool ConfirmShortcutReplacement(string key, int digit, string occupant)
        {
            _confirmingShortcutReplacement = true;
            try
            {
                return MessageBox.Show(this, string.Format(UiStrings.Get("{0} is assigned to {1}. Replace it with {2}?"),
                    AppShortcuts.GetLabel(digit), occupant, key),
                    UiStrings.Get("Replace app shortcut?"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
            }
            finally { _confirmingShortcutReplacement = false; }
        }

        private void SetAppShortcut(string key, int? digit, Func<string, int, string, bool> confirmReplacement = null)
        {
            var provider = ShortcutSettingsProvider;
            if (provider?.WriteBlockReason is string blocked)
            {
                NotifyWindowActionFailure("Could not change the shortcut", blocked);
                return;
            }

            var previous = Settings.Default.AppShortcutProcesses;
            var slots = AppShortcuts.Read(previous);
            int old = Array.FindIndex(slots, app => AppShortcuts.AppComparer.Equals(app, key));
            if (old == digit || (old < 0 && digit == null))
                return;
            if (digit is int replacement && slots[replacement] is string occupant &&
                confirmReplacement?.Invoke(key, replacement, occupant) != true)
                return;

            if (old >= 0)
                slots[old] = null;
            if (digit.HasValue)
                slots[digit.Value] = key;
            var values = new StringCollection();
            values.AddRange(slots.Select(app => app ?? string.Empty).ToArray());
            Settings.Default.AppShortcutProcesses = values;
            string error;
            try
            {
                Settings.Default.Save();
                error = provider?.LastSaveError;
            }
            catch (Exception ex) when (PortableSettingsProvider.IsSettingsError(ex) || ex is ConfigurationErrorsException)
            {
                error = ex.Message;
            }
            if (error != null)
            {
                Settings.Default.AppShortcutProcesses = previous;
                NotifyWindowActionFailure("Could not change the shortcut", error);
                return;
            }

            ClearAppShortcut();
            foreach (var row in _unfilteredWindowList)
            {
                int assigned = Array.FindIndex(slots, app => app != null && AppShortcuts.AppComparer.Equals(row.AppKey, app));
                row.AppShortcut = assigned >= 0 ? assigned : null;
                row.ShortcutDigit = row.WindowShortcut ?? row.AppShortcut;
            }
            RefreshSearchChrome();
        }

        private void PopulateMoveDestinations(MenuItem parent, AppWindowViewModel row)
        {
            parent.Items.Clear();
            var rows = ActionRows(row);
            if (rows.Length > 1)
                parent.Header = string.Format(UiStrings.Get("Move {0} windows"), rows.Length);
            else
                parent.SetResourceReference(HeaderedItemsControl.HeaderProperty, "Ui.MoveToDesktop");
            var desktops = _virtualDesktopManager.GetDesktops().Where(desktop => desktop.Id != Guid.Empty).ToArray();
            var current = _virtualDesktopManager.GetWindowDesktopId(row.HWnd);
            parent.IsEnabled = desktops.Length > 1 && current.HasValue && row.OriginalProcessId != 0;
            if (!parent.IsEnabled)
                return;

            for (int i = 0; i < desktops.Length; i++)
            {
                var desktop = desktops[i];
                bool assigned = desktop.Id == current;
                var destination = new MenuItem
                {
                    Header = $"{i + 1}. {desktop.Name}",
                    IsEnabled = !assigned,
                    IsCheckable = assigned,
                    IsChecked = assigned
                };
                destination.Click += (_, _) => AfterRowMenu(() => MoveWindowsToDesktop(rows, current.Value, desktop));
                parent.Items.Add(destination);
            }
        }

        private void MoveWindowsToDesktop(AppWindowViewModel[] rows, Guid origin, VirtualDesktop destination)
        {
            string reason = "The selected window has closed.";
            int moved = MoveBatch(rows, origin, destination.Id, GetWindowDesktopId,
                (handle, id) => _virtualDesktopManager.TryMoveWindowToDesktop(handle, id, out reason));
            if (rows.Length != 1)
                return;
            if (moved == 1)
                _notifyIcon?.ShowBalloonTip(2800, UiStrings.Get("Window moved"),
                    string.Format(UiStrings.Get("Moved to {0} without switching desktops."), destination.Name), ToolTipIcon.Info);
            else
                NotifyWindowActionFailure("Could not move the window", reason);
        }

        private void NotifyWindowActionFailure(string title, string detail) =>
            _notifyIcon?.ShowBalloonTip(6000, UiStrings.Get(title), detail == null ? null : UiStrings.Get(detail), ToolTipIcon.Warning);

        private VirtualDesktop GetSearchDesktop(AppWindowViewModel row, out int number)
        {
            if (!_searchDesktopIds.TryGetValue(row.HWnd, out var id))
                _searchDesktopIds[row.HWnd] = id = GetWindowDesktopId(row.HWnd);
            int index = id.HasValue ? _desktopColumns.FindIndex(column => column.Desktop.Id == id.Value) : -1;
            index = Math.Max(index, 0);
            number = _desktopColumns.Count == 0 ? 0 : index + 1;
            return number == 0 ? null : _desktopColumns[index].Desktop;
        }
    }

    public sealed class HighlightSwatchConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var swatch = value is HighlightRule rule
                ? new ConfiguredColor(string.Empty, rule.ColorHex).Color
                : HighlightPalette.Find(value)?.Color;
            if (swatch is not Color color || color.A == 0)
                return Brushes.Transparent;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }
}
