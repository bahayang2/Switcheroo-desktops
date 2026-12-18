using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Switcheroo.Properties;

namespace Switcheroo
{
    public partial class MainWindow
    {
        private async Task RequestCloseAsync(IEnumerable<AppWindowViewModel> windows, bool wholeColumn = false)
        {
            var session = _windowCloser;
            if (session == null || _confirmingShortcutReplacement)
                return;

            var list = _visibleListBoxes.ElementAtOrDefault(_activeColumnIndex);
            var rows = windows.Where(row => row.IsOriginalWindowOpen && !row.IsBeingClosed)
                .DistinctBy(row => row.HWnd).ToArray();
            if (rows.Length == 0)
                return;

            var threshold = Settings.Default.CloseConfirmationThreshold;
            if (threshold is < 2 or > 10)
                threshold = 2;
            bool confirm = wholeColumn || rows.Length >= threshold || rows.Any(row => row.IsPinned);
            var targets = rows;
            if (confirm)
            {
                var dialog = new CloseConfirmationWindow(rows, wholeColumn, threshold) { Owner = this };
                // The panel normally dismisses itself on deactivation, ending the close session.
                _confirmingShortcutReplacement = true;
                try
                {
                    if (dialog.ShowDialog() != true || session != _windowCloser)
                        return;
                    if (threshold != dialog.Threshold)
                    {
                        Settings.Default.CloseConfirmationThreshold = dialog.Threshold;
                        Settings.Default.Save();
                    }
                    // The modal loop can outlive a window. Keep only the checked, still-eligible
                    // originals; WindowCloser checks identity again immediately before each native close.
                    targets = dialog.Targets.Where(row => row.IsOriginalWindowOpen && !row.IsBeingClosed &&
                        (!row.IsPinned || dialog.IncludePinned.IsChecked == true)).ToArray();
                }
                finally { _confirmingShortcutReplacement = false; }
            }

            if (targets.Length == 0)
                return;
            await CloseWindowsAsync(targets, abortOnFailure: false);
            if (session != _windowCloser || (!confirm && rows.Length == 1))
                return;

            var failed = targets.Where(row => row.IsOriginalWindowOpen).ToArray();
            if (list != null && list == _visibleListBoxes.ElementAtOrDefault(_activeColumnIndex) &&
                list.SelectedItems.Cast<AppWindowViewModel>().All(rows.Contains))
                SelectFailedRows(failed);
            ShowBatchStatus("Closed: {0} · Failed: {1}", targets.Length - failed.Length, failed.Length);
        }
    }
}
