using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Switcheroo.Core;

namespace Switcheroo
{
    public partial class SavedSearchWindow : Window
    {
        private readonly List<SavedSearch> _items;
        private readonly List<VirtualDesktop> _desktops;
        private bool _confirmDelete;
        private string _resolvedQuery;

        internal SavedSearchWindow(List<SavedSearch> items, SavedSearch selected, string current, List<VirtualDesktop> desktops)
        {
            InitializeComponent();
            _items = items;
            _desktops = desktops;
            Title = UiStrings.Get(selected == null ? "Save current search…" : "Manage saved searches…");
            SearchName.TextChanged += UpdateEditState;
            Query.TextChanged += UpdateEditState;
            if (selected == null)
            {
                Entries.Visibility = Delete.Visibility = Visibility.Collapsed;
                Query.Text = current;
            }
            else
            {
                Entries.ItemsSource = items;
                Entries.SelectedItem = selected;
            }
            Loaded += (_, _) => { SearchName.Focus(); SearchName.SelectAll(); };
        }

        private void UpdateEditState(object sender, TextChangedEventArgs e)
        {
            _confirmDelete = false;
            Status.Text = "";
            if (Entries.SelectedItem is not SavedSearch item) return;
            bool edited = SearchName.Text != item.Name || Query.Text != (_resolvedQuery ?? item.Query);
            Entries.IsEnabled = Delete.IsEnabled = !edited;
            Revert.Visibility = edited ? Visibility.Visible : Visibility.Collapsed;
            if (edited)
                Status.Text = UiStrings.Get("Save or revert changes before switching searches.");
            else if (_resolvedQuery == null)
                Status.Text = UiStrings.Get("Desktop unavailable. Edit the desktop filter.");
        }

        private void EntryChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Entries.SelectedItem is not SavedSearch item)
                return;
            _resolvedQuery = item.Resolve(_desktops);
            RestoreEntry(item);
        }

        private void RestoreEntry(SavedSearch item)
        {
            SearchName.Text = item.Name;
            Query.Text = _resolvedQuery ?? item.Query;
        }

        private void Revert_Click(object sender, RoutedEventArgs e)
        {
            RestoreEntry((SavedSearch)Entries.SelectedItem);
            SearchName.Focus();
            SearchName.SelectAll();
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            _confirmDelete = false;
            var name = SearchName.Text.Trim();
            var query = Query.Text.Trim();
            if (!SavedSearch.Valid(name, query) || _items.Any(item => !ReferenceEquals(item, Entries.SelectedItem) &&
                string.Equals(item.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
            {
                Status.Text = UiStrings.Get("Enter a unique name and a search query.");
                return;
            }
            var updated = SavedSearch.Create(name, query, _desktops);
            int index = Entries.SelectedIndex;
            if (updated == null || (index >= 0 && _items[index].Resolve(_desktops) == null &&
                SavedSearch.SameDesktopFilters(query, _items[index].Query)))
            {
                Status.Text = UiStrings.Get("Desktop unavailable. Edit the desktop filter.");
                return;
            }
            var items = _items.ToList();
            if (index < 0)
                items.Add(updated);
            else
                items[index] = updated;
            Commit(items);
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (!_confirmDelete)
            {
                _confirmDelete = true;
                Status.Text = UiStrings.Get("Click Delete again to remove this search.");
                return;
            }
            var items = _items.ToList();
            items.RemoveAt(Entries.SelectedIndex);
            Commit(items);
        }

        private void Commit(List<SavedSearch> items)
        {
            if (!TitleFormatter.Anonymize && SavedSearch.Write(items))
                DialogResult = true;
            else
                Status.Text = UiStrings.Get("Could not save searches.");
        }
    }
}
