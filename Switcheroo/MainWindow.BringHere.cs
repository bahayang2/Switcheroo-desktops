using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Switcheroo
{
    public partial class MainWindow
    {
        private void BringHere_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem { CommandParameter: AppWindowViewModel[] rows })
                AfterRowMenu(() => BringHere(rows, false));
        }

        private void BringSelectionHere()
        {
            var list = _visibleListBoxes.ElementAtOrDefault(_activeColumnIndex);
            if (list?.SelectedItem is AppWindowViewModel row)
                BringHere(ActionRows(row), true);
        }

        private void BringHere(AppWindowViewModel[] rows, bool activateSingle)
        {
            var panel = new WindowInteropHelper(this).Handle;
            BringRowsHere(rows, () => _virtualDesktopManager.GetCurrentDesktopId(panel),
                GetWindowDesktopId, (handle, id) => _virtualDesktopManager.TryMoveWindowToDesktop(handle, id, out _),
                activateSingle ? row => SwitchAndHide(() => AltTabDiagnosticActivate(row.AppWindow, false), false) : null);
        }

        private void BringRowsHere(AppWindowViewModel[] rows, Func<Guid?> currentDesktop,
            Func<IntPtr, Guid?> desktopOf, Func<IntPtr, Guid, bool> move, Action<AppWindowViewModel> activate)
        {
            // Each selection is column-local. Use the displayed source snapshot, never
            // the active column as the destination or a newly moved window as the source.
            var row = rows[0];
            if (currentDesktop() is not Guid target || target == Guid.Empty ||
                !_searchDesktopIds.TryGetValue(row.HWnd, out var snapshot) ||
                snapshot is not Guid source || source == Guid.Empty)
            {
                ShowBatchStatus("Desktop unavailable. Moved: {0} · Failed: {1}", 0, rows.Length);
                return;
            }

            bool Move(IntPtr handle, Guid destination)
            {
                // Undo returns to the original desktop even if the panel has since moved.
                if (destination == target && currentDesktop() != target)
                    return false;
                return move(handle, destination) && desktopOf(handle) == destination;
            }

            int count = MoveBatch(rows, source, target, desktopOf, Move);
            if (activate == null || rows.Length != 1 || count != 1)
                return;

            // MoveBatch refreshes the list; never activate the replacement selection.
            if (currentDesktop() == target && desktopOf(row.HWnd) == target && row.IsOriginalWindowOpen)
            {
                // Successful Ctrl+Enter ends the panel session; menu moves keep their undo.
                ClearUndo();
                activate(row);
            }
            else
                ShowBatchStatus("Moved: {0} · Failed: {1}", 0, 1);
        }
    }
}
