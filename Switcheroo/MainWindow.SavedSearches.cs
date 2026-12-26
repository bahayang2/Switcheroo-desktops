using System;
using System.Collections.Generic;
using System.Linq;
using Switcheroo.Properties;

namespace Switcheroo
{
    public partial class MainWindow
    {
        private bool _editingSavedSearch;
        private bool _usedSavedSearch;
        private (string Data, List<SavedSearch> Items) _savedSearches;

        private List<SavedSearch> ReadSavedSearches()
        {
            var data = Settings.Default.SavedSearches;
            if (_savedSearches.Items == null || _savedSearches.Data != data)
                _savedSearches = (data, SavedSearch.Parse(data));
            return _savedSearches.Items;
        }

        private void ResetSavedSearchesForPrivacy()
        {
            FilterPopup.IsOpen = false;
            FilterChoices.ItemsSource = null;
            if (!TitleFormatter.Anonymize)
                return;

            // Edits can retain parts of a saved query. Undo can restore it even after Clear().
            if (_usedSavedSearch || tb.Text.StartsWith('@'))
                tb.Clear();
            ResetSearchHistory();
        }

        private void ResetSearchHistory()
        {
            _usedSavedSearch = false;
            _savedSearches = default;
            if (tb.IsUndoEnabled && (tb.CanUndo || tb.CanRedo))
            {
                tb.IsUndoEnabled = false;
                tb.IsUndoEnabled = true;
            }
        }

        private void ShowSavedSearches()
        {
            _completion = null;
            var options = new List<FilterChoice>();
            AddSavedSearches(options, tb.Text[1..].Trim());
            PresentChoices(options, true);
        }

        private void OpenSavedSearchEditor(bool manage)
        {
            var items = ReadSavedSearches();
            if (manage ? items.Count == 0 : items.Count >= SavedSearch.Limit) return;
            FilterPopup.IsOpen = false;
            ShowJumpHints(false);
            EditSavedSearch(items, manage ? items[0] : null);
        }

        private void AddSavedSearches(List<FilterChoice> options, string prefix)
        {
            var items = ReadSavedSearches();
            if (prefix == null)
            {
                if (HasSearchQuery && items.Count < SavedSearch.Limit)
                    options.Add(new(null, UiStrings.Get("Save current search…"), Command: () => EditSavedSearch(items, null)));
                if (items.Count > 0)
                    options.Add(new(null, UiStrings.Get("Manage saved searches…"), Command: () => EditSavedSearch(items, items[0])));
            }
            foreach (var item in items)
            {
                if (prefix == null || item.Name.Contains(prefix, StringComparison.OrdinalIgnoreCase))
                    options.Add(new(null, "@" + item.Name, Command: () => Apply(item)));
            }

            void Apply(SavedSearch item)
            {
                var query = item.Resolve(_desktopColumns.Select(c => c.Desktop).ToList());
                if (query == null)
                {
                    EditSavedSearch(items, item);
                    return;
                }
                FocusSearch();
                tb.Text = query;
                _usedSavedSearch = true;
                tb.CaretIndex = query.Length;
                FilterPopup.IsOpen = false;
            }
        }

        private void EditSavedSearch(List<SavedSearch> items, SavedSearch item)
        {
            var dialog = new SavedSearchWindow(items, item, tb.Text, _desktopColumns.Select(c => c.Desktop).ToList())
            {
                Owner = this
            };
            _editingSavedSearch = true;
            try { dialog.ShowDialog(); }
            finally { _editingSavedSearch = false; }
            FocusSearch();
        }
    }
}
