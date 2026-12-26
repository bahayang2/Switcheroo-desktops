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
        private (string Data, List<SavedSearch> Items, List<FilterChoice> Choices) _savedSearches;

        private List<SavedSearch> ReadSavedSearches()
        {
            var data = Settings.Default.SavedSearches;
            if (_savedSearches.Items == null || _savedSearches.Data != data)
            {
                var items = SavedSearch.Parse(data);
                var choices = items.Select(item => new FilterChoice(null, "@" + item.Name,
                    Command: () => ApplySavedSearch(items, item))).ToList();
                _savedSearches = (data, items, choices);
            }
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
            if (FilterPopup.IsOpen && FilterChoices.ItemsSource is List<FilterChoice> current && current.SequenceEqual(options))
                return;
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
            for (int i = 0; i < items.Count; i++)
            {
                if (prefix == null || items[i].Name.Contains(prefix, StringComparison.OrdinalIgnoreCase))
                    options.Add(_savedSearches.Choices[i]);
            }
        }

        private void ApplySavedSearch(List<SavedSearch> items, SavedSearch item)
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
