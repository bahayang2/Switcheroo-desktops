using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;

namespace Switcheroo
{
    public partial class CloseConfirmationWindow : Window
    {
        private readonly WindowChoice[] _choices;
        private readonly AppGroup[] _groups;
        internal AppWindowViewModel[] Targets { get; private set; }
        internal int Threshold => (int)ThresholdPicker.SelectedItem;

        internal CloseConfirmationWindow(AppWindowViewModel[] rows, bool wholeColumn, int threshold)
        {
            InitializeComponent();
            Prompt.Text = UiStrings.Get(wholeColumn ? "Close windows in this column?" : "Close selected windows?");
            ThresholdPicker.ItemsSource = Enumerable.Range(2, 9);
            ThresholdPicker.SelectedItem = threshold;
            _choices = rows.Select(row => new WindowChoice(row, UpdateCounts)).ToArray();
            _groups = _choices.GroupBy(choice => string.IsNullOrWhiteSpace(choice.Row.ProcessTitle)
                    ? UiStrings.Get("Unknown app") : choice.Row.ProcessTitle, StringComparer.OrdinalIgnoreCase)
                .Select(group => new AppGroup(group.Key, group.ToArray(), SetChecked))
                .OrderByDescending(group => group.Windows.Length).ThenBy(group => group.Title).ToArray();
            IncludePinned.Visibility = _choices.Any(choice => choice.IsPinned) ? Visibility.Visible : Visibility.Collapsed;
            UpdateCounts();
            Applications.ItemsSource = _groups;
        }

        private void IncludePinned_Changed(object sender, RoutedEventArgs e)
        {
            bool include = IncludePinned.IsChecked == true;
            foreach (var choice in _choices.Where(choice => choice.IsPinned))
                choice.SetState(include, include);
            UpdateCounts();
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e) => SetChecked(_choices, true);
        private void SelectNone_Click(object sender, RoutedEventArgs e) => SetChecked(_choices, false);

        private void SetChecked(IEnumerable<WindowChoice> choices, bool value)
        {
            foreach (var choice in choices.Where(choice => choice.IsEnabled))
                choice.SetState(true, value);
            UpdateCounts();
        }

        private void UpdateCounts()
        {
            // Keep the original close order and the existing group containers (including expansion and focus).
            Targets = _choices.Where(choice => choice.IsChecked).Select(choice => choice.Row).ToArray();
            foreach (var group in _groups)
                group.Refresh();
            Totals.Text = string.Format(UiStrings.Get("Total: {0}   ·   Pinned: {1}   ·   To close: {2}"),
                _choices.Length, _choices.Count(choice => choice.IsPinned), Targets.Length);
            SelectAll.IsEnabled = _choices.Any(choice => choice.IsEnabled && !choice.IsChecked);
            SelectNone.IsEnabled = Targets.Length > 0;
            ConfirmButton.Content = string.Format(UiStrings.Get("Close ({0})"), Targets.Length);
            ConfirmButton.IsEnabled = Targets.Length > 0;
        }

        private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;

        private sealed class WindowChoice : INotifyPropertyChanged
        {
            private readonly Action _changed;
            private bool _checked;

            internal WindowChoice(AppWindowViewModel row, Action changed)
            {
                Row = row;
                _changed = changed;
                IsPinned = row.IsPinned;
                _checked = IsEnabled = !IsPinned;
                // Search markup, real captions and aliases must never leak into anonymous text or tooltips.
                Title = TitleFormatter.Anonymize ? TitleFormatter.GetFakeTitle(row.HWnd.ToInt32())
                    : row.WindowAlias == null ? row.WindowTitle : $"{row.WindowAlias} — {row.WindowTitle}";
            }

            internal AppWindowViewModel Row { get; }
            public string Title { get; }
            public bool IsPinned { get; }
            public bool IsEnabled { get; private set; }
            public bool IsChecked
            {
                get => _checked;
                set
                {
                    if (!IsEnabled || _checked == value) return;
                    SetState(true, value);
                    _changed();
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;

            internal void SetState(bool enabled, bool selected)
            {
                if (IsEnabled == enabled && _checked == selected) return;
                IsEnabled = enabled;
                _checked = selected;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
            }
        }

        private sealed class AppGroup : INotifyPropertyChanged
        {
            private readonly Action<IEnumerable<WindowChoice>, bool> _setChecked;
            private int _eligible;
            private int _selected;

            internal AppGroup(string title, WindowChoice[] windows, Action<IEnumerable<WindowChoice>, bool> setChecked)
            {
                Title = title;
                Windows = windows;
                _setChecked = setChecked;
            }

            public string Title { get; }
            public WindowChoice[] Windows { get; }
            public bool IsEnabled => _eligible > 0;
            public string CountLabel => $"{_selected} / {Windows.Length}";
            // The mixed state is derived, never a third user-selectable option.
            public bool? IsChecked
            {
                get => _selected == 0 ? false : _selected == _eligible ? true : null;
                set { if (value.HasValue) _setChecked(Windows, value.Value); }
            }

            public event PropertyChangedEventHandler PropertyChanged;

            internal void Refresh()
            {
                _eligible = Windows.Count(window => window.IsEnabled);
                _selected = Windows.Count(window => window.IsChecked);
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
            }
        }
    }
}
