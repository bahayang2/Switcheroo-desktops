using System;
using System.Collections.Generic;
using System.Linq;

namespace Switcheroo
{
    public partial class MainWindow
    {
        private bool _editingSavedSearch;
        private bool _usedSavedSearch;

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

        private void AddSavedSearches(List<FilterChoice> options, string prefix)
        {
            var items = SavedSearch.Read();
            if (prefix == null)
            {
                if (HasSearchQuery && items.Count < SavedSearch.Limit)
                    options.Add(new(null, UiStrings.Get("Save current search…"), Command: () => Edit(null)));
                if (items.Count > 0)
                    options.Add(new(null, UiStrings.Get("Manage saved searches…"), Command: () => Edit(items[0])));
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
                    Edit(item);
                    return;
                }
                FocusSearch();
                tb.Text = query;
                _usedSavedSearch = true;
                tb.CaretIndex = query.Length;
                FilterPopup.IsOpen = false;
            }

            void Edit(SavedSearch item)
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
}
