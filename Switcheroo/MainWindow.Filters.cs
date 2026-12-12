using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Switcheroo.Core;
using Filter = Switcheroo.WindowSearchQuery.Filter;

namespace Switcheroo
{
    public partial class MainWindow
    {
        private sealed record FilterChoice(string Token, string Label, int Count);
        private Filter? _completion;
        private string _tagQuery;

        private void WireDesktopFilter(Border header, VirtualDesktop desktop)
        {
            header.Cursor = Cursors.Hand;
            header.SetResourceReference(ToolTipProperty, "Ui.FilterByDesktop");
            header.MouseLeftButtonUp += (_, e) =>
            {
                int number = _desktopColumns.FindIndex(c => c.Desktop.Id == desktop.Id) + 1;
                if (number > 0)
                    EditFilter(null, $"desktop:{number}");
                e.Handled = true;
            };
        }

        private void AppFilter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: AppWindowViewModel row })
            {
                var app = row.AppKey ?? row.ProcessTitle;
                if (!string.IsNullOrWhiteSpace(app) && !app.Contains('"'))
                    EditFilter(null, WindowSearchQuery.AppToken(app));
            }
            e.Handled = true;
        }

        private void UpdateFilterControls()
        {
            var query = tb.IsEnabled ? tb.Text : "";
            if (_tagQuery == query)
                return;
            _tagQuery = query;
            FilterPopup.IsOpen = false;
            FilterTags.Children.Clear();
            foreach (var filter in new WindowSearchQuery(query).Filters)
            {
                var tag = new Button
                {
                    Style = (Style)FindResource("PaletteButton"),
                    Margin = new Thickness(0, 4, 4, 0),
                    Padding = new Thickness(6, 2, 6, 2),
                    Content = new TextBlock
                    {
                        Text = "×  " + filter.Token, MaxWidth = 220,
                        TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = filter.Token
                    }
                };
                tag.SetResourceReference(BackgroundProperty, "ControlBackgroundBrush");
                tag.SetResourceReference(ToolTipProperty, "Ui.RemoveFilter");
                AutomationProperties.SetName(tag, UiStrings.Get("Remove filter") + ": " + filter.Token);
                tag.Click += (_, _) => EditFilter(filter, "");
                FilterTags.Children.Add(tag);
            }
        }

        private void EditFilter(Filter? target, string token)
        {
            FilterPopup.IsOpen = false;
            FocusSearch();
            var query = tb.Text;
            var edit = target ?? new WindowSearchQuery(query).Filters
                .FirstOrDefault(f => token.StartsWith(f.Kind + ":", StringComparison.OrdinalIgnoreCase),
                    new Filter(query.Length, "", ""));
            tb.Text = WindowSearchQuery.Replace(query, edit, token, out int caret);
            tb.CaretIndex = caret;
            FilterPopup.IsOpen = false;
        }

        private void AddFilter_Click(object sender, RoutedEventArgs e)
        {
            FocusSearch();
            ShowFilterChoices(null);
        }

        private void FilterCaretChanged(object sender, RoutedEventArgs e)
        {
            if (!tb.IsKeyboardFocused)
                return;
            // TextBox may raise SelectionChanged before the edit's TextChanged notification.
            UpdateFilterControls();
            if (tb.SelectionLength == 0 && WindowSearchQuery.CompletionAt(tb.Text, tb.CaretIndex) is Filter filter)
                ShowFilterChoices(filter);
            else
                FilterPopup.IsOpen = false;
        }

        private void FilterFocusLost(object sender, KeyboardFocusChangedEventArgs e) =>
            FilterPopup.IsOpen = false;

        private void ShowFilterChoices(Filter? target)
        {
            var rows = _unfilteredWindowList;
            if (rows == null)
                return;
            _completion = target;
            var prefix = target?.Token[(target.Value.Kind.Length + 1)..].TrimStart('"') ?? "";
            var options = new List<FilterChoice>();
            if (target == null)
                options.Add(new("is:pinned", "is:pinned", rows.Count(row => row.IsPinned)));
            if (target?.Kind != "app")
            {
                var counts = new int[_desktopColumns.Count + 1];
                foreach (var row in rows)
                {
                    GetSearchDesktop(row, out int number);
                    counts[number]++;
                }
                for (int i = 1; i < counts.Length; i++)
                {
                    var name = _desktopColumns[i - 1].Desktop.Name;
                    if (i.ToString().StartsWith(prefix) || name.Contains(prefix, StringComparison.OrdinalIgnoreCase))
                        options.Add(new($"desktop:{i}", $"desktop:{i}  {name}", counts[i]));
                }
            }
            if (target?.Kind != "desktop")
            {
                var groups = rows.Select(row => row.AppKey ?? row.ProcessTitle)
                    .Where(app => !string.IsNullOrWhiteSpace(app) && !app.Contains('"')
                        && app.Contains(prefix, StringComparison.OrdinalIgnoreCase))
                    .GroupBy(app => app, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase);
                foreach (var group in groups)
                {
                    var token = WindowSearchQuery.AppToken(group.Key);
                    options.Add(new(token, token, group.Count()));
                }
            }
            FilterChoices.ItemsSource = options;
            FilterChoices.SelectedIndex = options.Count > 0 && prefix.Length == 0 ? 0 : -1;
            FilterPopup.IsOpen = options.Count > 0;
            if (FilterPopup.IsOpen)
                FilterChoices.ScrollIntoView(options[0]);
        }

        private void FilterChoice_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is ListBoxItem { Content: FilterChoice choice })
            {
                e.Handled = true;
                EditFilter(_completion, choice.Token);
            }
        }

        private bool HandleFilterKey(Key key, ModifierKeys modifiers)
        {
            if (!FilterPopup.IsOpen)
                return false;
            if (key is Key.Tab or Key.F1)
                FilterPopup.IsOpen = false;
            if (modifiers != ModifierKeys.None)
                return false;
            switch (key)
            {
                case Key.Escape:
                    FilterPopup.IsOpen = false;
                    _helpEscape = true;
                    return true;
                case Key.Up:
                case Key.Down:
                    int count = FilterChoices.Items.Count;
                    int current = FilterChoices.SelectedIndex;
                    FilterChoices.SelectedIndex = key == Key.Down ? (current + 1) % count
                        : current <= 0 ? count - 1 : current - 1;
                    FilterChoices.ScrollIntoView(FilterChoices.SelectedItem);
                    return true;
                case Key.Enter when FilterChoices.SelectedItem is FilterChoice choice:
                    EditFilter(_completion, choice.Token);
                    return true;
                default:
                    return false;
            }
        }
    }
}
