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
        private sealed record FilterChoice(string Token, string Label, int? Count = null, Action Command = null)
        {
            // WPF also uses the item's text for its automation name.
            public override string ToString() => Count.HasValue
                ? string.Format(UiStrings.Get("{0}, results: {1}"), Label, Count)
                : Label;
        }
        private Filter? _completion;
        private WindowSearchQuery _tagQuery;
        private (string Text, WindowSearchQuery Parsed) _currentQuery;

        private WindowSearchQuery ParseCurrentQuery(string query)
        {
            if (_currentQuery.Text != query)
                _currentQuery = (query, new WindowSearchQuery(query));
            return _currentQuery.Parsed;
        }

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

        private void MonitorFilter_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is not Button { DataContext: AppWindowViewModel { MonitorLabel: string number } }) return;
            FocusSearch();
            var query = tb.Text;
            var token = "monitor:" + number;
            bool remove = false;
            foreach (var filter in ParseCurrentQuery(query).Filters.Where(f => f.Kind == "monitor").Reverse())
            {
                remove |= filter.Token.Equals(token, StringComparison.OrdinalIgnoreCase);
                query = WindowSearchQuery.Replace(query, filter, "", out _);
            }
            tb.Text = remove ? query : WindowSearchQuery.Replace(query, new Filter(query.Length, "", ""), token, out _);
            tb.CaretIndex = tb.Text.Length;
            FilterPopup.IsOpen = false;
        }

        private void UpdateFilterControls()
        {
            var query = tb.IsEnabled ? tb.Text : "";
            UpdateDesktopScopes(query);
            ShowFilterRepairs(query);
            UpdateFilterTags(query);
        }

        private void UpdateFilterTags(string query)
        {
            var parsed = ParseCurrentQuery(query);
            if (_tagQuery == parsed)
                return;
            var previous = _tagQuery;
            _tagQuery = parsed;
            // A moving caret will refresh or dismiss the completion in SelectionChanged.
            if (FilterPopup.IsOpen)
            {
                bool moving = _completion is Filter active
                    ? tb.CaretIndex != active.Start + active.Token.Length
                    : query.StartsWith('@') && tb.CaretIndex == query.Length && previous?.Text.Length != query.Length;
                if (!moving || !tb.IsKeyboardFocused || tb.SelectionLength != 0)
                    FilterPopup.IsOpen = false;
            }
            ClearSearchButton.Visibility = parsed.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            // Each click captures the token's position as well as its text.
            if (previous != null && previous.Filters.SequenceEqual(parsed.Filters))
                return;
            FilterTags.Children.Clear();
            ClearAllFilters.Visibility = parsed.HasFilters ? Visibility.Visible : Visibility.Collapsed;
            foreach (var filter in parsed.Filters)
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
            tb.Text = WindowSearchQuery.Replace(query, FilterToEdit(query, target, token), token, out int caret);
            tb.CaretIndex = caret;
            FilterPopup.IsOpen = false;
        }

        private Filter FilterToEdit(string query, Filter? target, string token) =>
            target ?? ParseCurrentQuery(query).Filters
                .FirstOrDefault(f => token.StartsWith(f.Kind + ":", StringComparison.OrdinalIgnoreCase) &&
                    (f.Kind != "is" || f.Token[3..].Trim('"').Equals("pinned", StringComparison.OrdinalIgnoreCase)
                        == token.Equals("is:pinned", StringComparison.OrdinalIgnoreCase)),
                    new Filter(query.Length, "", ""));

        private bool MatchesFilters(WindowSearchQuery search, AppWindowViewModel row)
        {
            if (!search.HasDesktopFilter) return search.Matches(row, null, 0);
            var desktop = GetSearchDesktop(row, out int number);
            // Unassigned windows are displayed in column one, but their location is unknown.
            if (search.RelativeDesktop && _searchDesktopIds[row.HWnd] != desktop?.Id) return false;
            return search.Matches(row, desktop, number, _currentDesktopId);
        }

        private Guid? _currentDesktopId;
        private bool _syncingDesktopScopes;

        private void RefreshDesktopLocation()
        {
            var id = _virtualDesktopManager.GetCurrentDesktopId(new System.Windows.Interop.WindowInteropHelper(this).Handle);
            _currentDesktopId = _desktopColumns.Any(c => c.Desktop.Id == id) ? id : null;
            UpdateDesktopScopes(tb.Text);
        }

        private void UpdateDesktopScopes(string query)
        {
            bool multiple = _desktopColumns.Count > 1;
            var desktopFilters = ParseCurrentQuery(query).Filters.Where(f => f.Kind == "desktop").ToArray();
            bool unknown = !_currentDesktopId.HasValue;
            foreach (var column in _desktopColumns)
                column.Location.Visibility = multiple && column.Desktop.Id == _currentDesktopId
                    ? Visibility.Visible : Visibility.Collapsed;
            DesktopScopes.Visibility = multiple || (unknown && desktopFilters.Length != 0)
                ? Visibility.Visible : Visibility.Collapsed;
            ScopeHere.IsEnabled = ScopeOther.IsEnabled = !unknown;
            ScopeUnavailable.Visibility = unknown ? Visibility.Visible : Visibility.Collapsed;
            _syncingDesktopScopes = true;
            try
            {
                ScopeAll.IsChecked = desktopFilters.Length == 0;
                ScopeHere.IsChecked = desktopFilters.Any(f => f.Token.Equals("desktop:current", StringComparison.OrdinalIgnoreCase));
                ScopeOther.IsChecked = desktopFilters.Any(f => f.Token.Equals("desktop:other", StringComparison.OrdinalIgnoreCase));
            }
            finally { _syncingDesktopScopes = false; }
        }

        private void DesktopScope_Changed(object sender, RoutedEventArgs e)
        {
            if (_syncingDesktopScopes) return;
            FocusSearch();
            var query = tb.Text;
            foreach (var filter in ParseCurrentQuery(query).Filters.Where(f => f.Kind == "desktop").Reverse())
                query = WindowSearchQuery.Replace(query, filter, "", out _);
            var token = (sender as FrameworkElement)?.Tag as string;
            tb.Text = token == null ? query : WindowSearchQuery.Replace(query, new Filter(query.Length, "", ""), token, out _);
            tb.CaretIndex = tb.Text.Length;
            FilterPopup.IsOpen = false;
            UpdateDesktopScopes(tb.Text);
        }

        private string GetForegroundProcessTitle() =>
            _foregroundWindow == null ? "" : new AppWindow(_foregroundWindow.HWnd).ProcessTitle;

        // All choices share the same text. Match it once, before the display cap.
        private AppWindowViewModel[] TextCandidates(string text, IEnumerable<AppWindowViewModel> rows)
        {
            if (string.IsNullOrWhiteSpace(text)) return rows.ToArray();
            var context = new WindowFilterContext<AppWindowViewModel>
            {
                Windows = rows,
                GetForegroundWindowProcessTitle = GetForegroundProcessTitle
            };
            return new WindowFilterer().Candidates(context, text).ToArray();
        }

        private void CycleRepair(int direction)
        {
            var actions = FilterRepairs.Children.Cast<Button>().Append(EmptyClearButton).ToArray();
            int index = Array.FindIndex(actions, button => button.IsKeyboardFocused);
            if (index < 0 && direction == -1) index = 0;
            var next = actions[(index + direction + actions.Length) % actions.Length];
            next.Focus();
            next.BringIntoView();
        }

        private int[] CountFilterRepairs(WindowSearchQuery search)
        {
            if (search.Filters.Count == 1)
                return [TextCandidates(search.Text, _unfilteredWindowList).Length];

            // Filters are conjunctive: only a row failing exactly one token can be recovered.
            var conditions = search.Filters.Select(f => new WindowSearchQuery(f.Token)).ToArray();
            var counts = new int[conditions.Length];
            var pending = new Dictionary<AppWindowViewModel, int>();
            foreach (var row in _unfilteredWindowList)
            {
                int failed = -1;
                for (int i = 0; i < conditions.Length; i++)
                {
                    if (MatchesFilters(conditions[i], row)) continue;
                    if (failed >= 0)
                    {
                        failed = -1;
                        break;
                    }
                    failed = i;
                }
                if (failed < 0) continue;
                if (search.Text.Length == 0) counts[failed]++;
                else pending.Add(row, failed);
            }
            if (pending.Count != 0)
                foreach (var row in TextCandidates(search.Text, pending.Keys))
                    counts[pending[row]]++;
            return counts;
        }

        private void ShowFilterRepairs(string query)
        {
            FilterRepairs.Children.Clear();
            if (query.Length == 0 || _matchCount != 0 || _unfilteredWindowList == null) return;
            var search = ParseCurrentQuery(query);
            if (!search.HasFilters) return;
            var counts = CountFilterRepairs(search);
            for (int i = 0; i < counts.Length; i++)
            {
                int count = counts[i];
                if (count == 0) continue;
                var filter = search.Filters[i];
                var text = string.Format(UiStrings.Get("Remove {0} · {1} results"), filter.Token, count);
                var button = new Button
                {
                    Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis },
                    ToolTip = text, Margin = new Thickness(0, 0, 0, 6), MaxWidth = 360
                };
                AutomationProperties.SetName(button, text);
                button.Click += (_, _) => EditFilter(filter, "");
                FilterRepairs.Children.Add(button);
            }
        }

        private void AddFilter_Click(object sender, RoutedEventArgs e) => OpenFilterMenu();

        private void OpenFilterMenu()
        {
            FocusSearch();
            ShowFilterChoices(null);
        }

        private void FilterCaretChanged(object sender, RoutedEventArgs e)
        {
            if (!tb.IsKeyboardFocused)
                return;
            UpdateFilterTags(tb.Text);
            if (tb.SelectionLength == 0 && tb.CaretIndex == tb.Text.Length && tb.Text.StartsWith('@')
                && !TitleFormatter.Anonymize)
                ShowSavedSearches();
            else if (tb.SelectionLength == 0 && WindowSearchQuery.CompletionAt(tb.Text, tb.CaretIndex) is Filter filter)
                ShowFilterChoices(filter);
            else
                FilterPopup.IsOpen = false;
        }

        private void FilterFocusLost(object sender, KeyboardFocusChangedEventArgs e) =>
            FilterPopup.IsOpen = false;

        private void RefreshFilterChoices()
        {
            // The @ picker shares this popup but has no window counts to refresh.
            if (!FilterPopup.IsOpen || !FilterChoices.Items.Cast<FilterChoice>().Any(c => c.Count.HasValue))
                return;

            var selected = FilterChoices.SelectedItem as FilterChoice;
            ShowFilterChoices(_completion);
            FilterChoices.SelectedItem = selected == null ? null : FilterChoices.Items.Cast<FilterChoice>()
                .FirstOrDefault(c => c.Token == selected.Token && c.Label == selected.Label);
            if (FilterChoices.SelectedItem != null)
                FilterChoices.ScrollIntoView(FilterChoices.SelectedItem);
        }

        private void ShowFilterChoices(Filter? target)
        {
            var rows = _unfilteredWindowList;
            if (rows == null)
                return;
            _completion = target;
            var prefix = target?.Token[(target.Value.Kind.Length + 1)..].TrimStart('"') ?? "";
            var options = new List<FilterChoice>();
            var query = tb.Text;
            var baseQuery = target is Filter editing
                ? new WindowSearchQuery(WindowSearchQuery.Replace(query, editing, "", out _))
                : ParseCurrentQuery(query);
            var candidates = TextCandidates(baseQuery.Text, rows);
            void AddChoice(string token, string label)
            {
                var updated = new WindowSearchQuery(WindowSearchQuery.Replace(query, FilterToEdit(query, target, token), token, out _));
                options.Add(new(token, label, candidates.Count(row => MatchesFilters(updated, row))));
            }
            if (target == null)
            {
                AddChoice("is:pinned", "is:pinned");
                if (!TitleFormatter.Anonymize)
                    AddSavedSearches(options, null);
            }
            // Keep pinned and saved-search commands at their stable keyboard positions.
            int commandCount = options.Count;
            if (target == null || target.Value.Kind == "desktop")
            {
                for (int i = 1; i <= _desktopColumns.Count; i++)
                {
                    var name = _desktopColumns[i - 1].Desktop.Name;
                    if (i.ToString().StartsWith(prefix) || name.Contains(prefix, StringComparison.OrdinalIgnoreCase))
                        AddChoice($"desktop:{i}", $"desktop:{i}  {name}");
                }
                if ("current".StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    AddChoice("desktop:current", $"desktop:current  {UiStrings.Get("Current desktop")}");
                if ("other".StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    AddChoice("desktop:other", $"desktop:other  {UiStrings.Get("Other desktops")}");
            }
            if (target == null || target.Value.Kind == "is")
            {
                if (target != null && "pinned".StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    AddChoice("is:pinned", "is:pinned");
                if ("minimized".StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    AddChoice("is:minimized", $"is:minimized  {UiStrings.Get("Minimized")}");
                if ("restored".StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    AddChoice("is:restored", $"is:restored  {UiStrings.Get("Not minimized")}");
            }
            if (_monitors.Count > 1 && (target == null || target.Value.Kind == "monitor"))
            {
                void AddMonitor(string value, string label)
                {
                    if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        AddChoice("monitor:" + value, $"monitor:{value}  {label}");
                }
                AddMonitor("current", UiStrings.Get("Current monitor"));
                AddMonitor("primary", UiStrings.Get("Primary monitor"));
                foreach (var screen in _monitors)
                    AddMonitor(screen.Number.ToString(), $"{screen.Bounds.Width} × {screen.Bounds.Height}");
            }
            if (target == null || target.Value.Kind == "app")
            {
                // Each app choice replaces the same token. Apply the other filters only once.
                var otherFilters = target == null
                    ? new WindowSearchQuery(WindowSearchQuery.Replace(query, FilterToEdit(query, null, "app:"), "", out _))
                    : baseQuery;
                var counts = candidates.Where(row => MatchesFilters(otherFilters, row))
                    .Select(row => row.AppKey ?? row.ProcessTitle)
                    .Where(app => !string.IsNullOrEmpty(app))
                    .GroupBy(app => app, StringComparer.OrdinalIgnoreCase)
                    .Select(group => (Name: group.Key, Count: group.Count())).ToArray();
                var groups = rows.Select(row => row.AppKey ?? row.ProcessTitle)
                    .Where(app => !string.IsNullOrWhiteSpace(app) && !app.Contains('"')
                        && app.Contains(prefix, StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(app => app, StringComparer.OrdinalIgnoreCase);
                foreach (var app in groups)
                {
                    var token = WindowSearchQuery.AppToken(app);
                    int count = 0;
                    foreach (var group in counts)
                        if (group.Name.Contains(app, StringComparison.OrdinalIgnoreCase))
                            count += group.Count;
                    options.Add(new(token, token, count));
                }
            }
            options = options.Take(commandCount).Concat(options.Skip(commandCount).OrderBy(option => option.Count == 0)).ToList();
            PresentChoices(options, prefix.Length == 0);
        }

        private void PresentChoices(List<FilterChoice> options, bool selectFirst)
        {
            if (options.Count > 0)
                HelpPopup.IsOpen = false;
            if (FilterChoices.ItemsSource is not List<FilterChoice> current || !current.SequenceEqual(options))
                FilterChoices.ItemsSource = options;
            FilterChoices.SelectedIndex = options.Count > 0 && selectFirst ? 0 : -1;
            FilterPopup.IsOpen = options.Count > 0;
            if (FilterPopup.IsOpen)
                FilterChoices.ScrollIntoView(FilterChoices.Items[0]);
        }

        private void FilterChoice_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is ListBoxItem { Content: FilterChoice choice })
            {
                e.Handled = true;
                ChooseFilter(choice);
            }
        }

        private void ChooseFilter(FilterChoice choice)
        {
            if (choice.Command == null)
                EditFilter(_completion, choice.Token);
            else
            {
                FilterPopup.IsOpen = false;
                if (!TitleFormatter.Anonymize)
                    choice.Command();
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
                    _suppressEscapeRelease = true;
                    return true;
                case Key.Up:
                case Key.Down:
                case Key.PageUp:
                case Key.PageDown:
                    int count = FilterChoices.Items.Count;
                    int current = FilterChoices.SelectedIndex;
                    if (key is Key.PageUp or Key.PageDown)
                    {
                        int page = Math.Max(1, (int)(GetScrollViewer(FilterChoices)?.ViewportHeight ?? 1));
                        int next = key == Key.PageDown ? current + page : current - page;
                        FilterChoices.SelectedIndex = Math.Clamp(next, 0, count - 1);
                    }
                    else
                        FilterChoices.SelectedIndex = key == Key.Down ? (current + 1) % count
                            : current <= 0 ? count - 1 : current - 1;
                    FilterChoices.ScrollIntoView(FilterChoices.SelectedItem);
                    return true;
                case Key.Enter when FilterChoices.SelectedItem is FilterChoice choice:
                    ChooseFilter(choice);
                    return true;
                default:
                    return false;
            }
        }
    }
}
