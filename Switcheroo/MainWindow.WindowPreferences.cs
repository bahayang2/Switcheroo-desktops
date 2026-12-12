using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Switcheroo.Properties;

namespace Switcheroo
{
    public partial class MainWindow
    {
        // A handle can be reused by the same process. Only a marker on the original
        // window survives a title change without also surviving its destruction.
        private readonly string _windowMarker = "Switcheroo." + Guid.NewGuid().ToString("N");
        private sealed record WindowPreference(int ProcessId, bool Pinned, string Alias, int? Shortcut);
        private readonly Dictionary<IntPtr, WindowPreference> _windowPreferences = new();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SetProp(IntPtr window, string name, IntPtr value);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetProp(IntPtr window, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr RemoveProp(IntPtr window, string name);

        private void PruneWindowPreferences()
        {
            foreach (var handle in _windowPreferences.Keys.ToArray())
                if (GetProp(handle, _windowMarker) == IntPtr.Zero)
                    _windowPreferences.Remove(handle);
        }

        private void ClearWindowPreferences()
        {
            foreach (var handle in _windowPreferences.Keys)
                RemoveProp(handle, _windowMarker);
            _windowPreferences.Clear();
        }

        private bool HasWindowShortcut(int slot) => _windowPreferences.Any(entry =>
            entry.Value.Shortcut == slot && GetProp(entry.Key, _windowMarker) != IntPtr.Zero);

        private void ApplyWindowPreferences(AppWindowViewModel row)
        {
            _windowPreferences.TryGetValue(row.HWnd, out var preference);
            if (preference?.ProcessId != row.OriginalProcessId) preference = null;
            row.WindowPinned = preference?.Pinned == true;
            row.IsPinned = row.AppPinned || row.WindowPinned;
            row.Alias = preference?.Alias;
            row.WindowShortcut = preference?.Shortcut;
            row.ShortcutDigit = row.WindowShortcut ?? row.AppShortcut;
        }

        private void SetWindowPreference(AppWindowViewModel row, bool pinned, string alias, int? slot)
        {
            if (!_unfilteredWindowList.Contains(row) || !row.IsOriginalWindowOpen ||
                (_windowPreferences.ContainsKey(row.HWnd) && GetProp(row.HWnd, _windowMarker) == IntPtr.Zero))
            {
                NotifyWindowActionFailure("Could not update this window", "The selected window has closed.");
                return;
            }
            alias = string.IsNullOrWhiteSpace(alias) ? null : alias.Trim();
            if (!pinned && alias == null && slot == null)
            {
                _windowPreferences.Remove(row.HWnd);
                RemoveProp(row.HWnd, _windowMarker);
            }
            else
            {
                if (!SetProp(row.HWnd, _windowMarker, new IntPtr(1)))
                {
                    NotifyWindowActionFailure("Could not update this window", "The window closed or access was denied.");
                    return;
                }
                _windowPreferences[row.HWnd] = new(row.OriginalProcessId, pinned, alias, slot);
            }
            ApplyWindowPreferences(row);
            ClearAppShortcut();
            if (HasSearchQuery)
                FilterList(tb.Text);
            else
            {
                TitleFormatter.FormatTitlesForDisplay(_unfilteredWindowList);
                foreach (var column in _desktopColumns)
                    RebindDesktopRows(column, PresentDesktopRows(column, searching: false));
                ExpandGroupFor(row);
                SelectSearchResult(row);
            }
        }

        private void PinWindow_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem { DataContext: AppWindowViewModel row })
                AfterRowMenu(() => SetWindowPreference(row, !row.WindowPinned, row.Alias, row.WindowShortcut));
        }

        private void PopulateWindowShortcuts(MenuItem parent, AppWindowViewModel row)
        {
            parent.Items.Clear();
            var apps = AppShortcuts.Read(Settings.Default.AppShortcutProcesses);
            foreach (int slot in AppShortcuts.DisplaySlots)
            {
                bool assigned = HasWindowShortcut(slot);
                string occupant = apps[slot] ?? UiStrings.Get(assigned ? "Assigned to a window" : "Available");
                var item = new MenuItem
                {
                    Header = string.Format(UiStrings.Get("{0} — {1}"), AppShortcuts.GetLabel(slot), occupant),
                    IsEnabled = !assigned && apps[slot] == null,
                    IsCheckable = row.WindowShortcut == slot, IsChecked = row.WindowShortcut == slot
                };
                item.Click += (_, _) => AfterRowMenu(() => SetWindowPreference(row, row.WindowPinned, row.Alias, slot));
                parent.Items.Add(item);
            }
            var clear = new MenuItem { Header = UiStrings.Get("Clear window shortcut"), IsEnabled = row.WindowShortcut != null };
            clear.Click += (_, _) => AfterRowMenu(() => SetWindowPreference(row, row.WindowPinned, row.Alias, null));
            parent.Items.Add(clear);
        }

        private void WindowAlias_Click(object sender, RoutedEventArgs e)
        {
            if (!TitleFormatter.Anonymize && sender is MenuItem { DataContext: AppWindowViewModel row })
                AfterRowMenu(() => EditWindowAlias(row));
        }

        private void EditWindowAlias(AppWindowViewModel row)
        {
            var label = UiStrings.Get("Window alias (leave blank to clear)");
            var input = new TextBox { Text = row.Alias ?? "", MaxLength = 80, Margin = new Thickness(0, 8, 0, 16) };
            AutomationProperties.SetName(input, label);
            var ok = new Button { Content = UiStrings.Get("OK"), IsDefault = true, MinWidth = 80 };
            ok.SetResourceReference(StyleProperty, "PrimaryActionButtonStyle");
            var cancel = new Button { Content = UiStrings.Get("Cancel"), IsCancel = true, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) };
            var dialog = new Window
            {
                Title = UiStrings.Get("Edit window alias…"), Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = 360, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                Content = new StackPanel
                {
                    Margin = new Thickness(16),
                    Children = { new TextBlock { Text = label }, input,
                        new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                            Children = { ok, cancel } } }
                }
            };
            dialog.SetResourceReference(BackgroundProperty, "ControlBackgroundBrush");
            dialog.SetResourceReference(ForegroundProperty, "PrimaryTextBrush");
            ok.Click += (_, _) => dialog.DialogResult = true;
            dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
            _confirmingShortcutReplacement = true;
            try
            {
                if (dialog.ShowDialog() == true)
                    SetWindowPreference(row, row.WindowPinned, input.Text, row.WindowShortcut);
            }
            finally { _confirmingShortcutReplacement = false; }
        }
    }
}
