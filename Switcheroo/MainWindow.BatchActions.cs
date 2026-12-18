using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Switcheroo.Core;

namespace Switcheroo
{
    public partial class MainWindow
    {
        private Action _undoMove;
        private long _undoDeadline;
        private DispatcherTimer _undoTimer;
        private DispatcherTimer _batchTimer;

        // Extended selection is local to each column. A menu on an unselected
        // row must never inherit a selection from another row or column.
        private AppWindowViewModel[] ActionRows(AppWindowViewModel row)
        {
            var list = _visibleListBoxes.ElementAtOrDefault(_activeColumnIndex);
            return list != null && list.SelectedItems.Contains(row)
                ? list.SelectedItems.Cast<AppWindowViewModel>().ToArray()
                : new[] { row };
        }

        private void PopulateBatchActions(ContextMenu menu, AppWindowViewModel row)
        {
            var rows = ActionRows(row);
            foreach (var item in menu.Items.OfType<MenuItem>())
            {
                if (item.Tag is not ("BatchClose" or "ClearSelection"))
                    continue;
                item.Visibility = rows.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
                item.Header = Equals(item.Tag, "BatchClose")
                    ? string.Format(UiStrings.Get("Close {0} windows"), rows.Length)
                    : UiStrings.Get("Clear selection");
                item.CommandParameter = rows;
                item.Click -= BatchMenu_Click;
                item.Click += BatchMenu_Click;
            }
        }

        private void BatchMenu_Click(object sender, RoutedEventArgs e)
        {
            var item = (MenuItem)sender;
            var rows = (AppWindowViewModel[])item.CommandParameter;
            var list = _visibleListBoxes.ElementAtOrDefault(_activeColumnIndex);
            if (rows.Length < 2 || list == null || !rows.All(list.SelectedItems.Contains))
                return;
            if (Equals(item.Tag, "ClearSelection"))
                AfterRowMenu(list.SelectedItems.Clear);
            else
                AfterRowMenu(async () => await RequestCloseAsync(rows));
        }

        private void MoveSelectionToAdjacentDesktop(int direction)
        {
            var list = _visibleListBoxes.ElementAtOrDefault(_activeColumnIndex);
            if (list?.SelectedItem is not AppWindowViewModel row)
                return;
            var rows = ActionRows(row);
            var desktops = _virtualDesktopManager.GetDesktops();
            var current = GetWindowDesktopId(row.HWnd);
            var destination = AdjacentDesktop(desktops, current, direction);
            if (destination == null)
            {
                ShowBatchStatus("No adjacent desktop. Moved: {0} · Failed: {1}", 0, rows.Length);
                return;
            }
            MoveWindowsToDesktop(rows, current.Value, destination);
        }

        private static VirtualDesktop AdjacentDesktop(IReadOnlyList<VirtualDesktop> desktops, Guid? current, int direction)
        {
            for (int i = 0; i < desktops.Count; i++)
                if (desktops[i].Id == current && current != Guid.Empty)
                    return desktops.ElementAtOrDefault(i + direction);
            return null;
        }

        private int MoveBatch(AppWindowViewModel[] rows, Guid origin, Guid destination,
            Func<IntPtr, Guid?> desktopOf, Func<IntPtr, Guid, bool> move, bool undo = false)
        {
            var moved = new List<AppWindowViewModel>();
            var failed = new List<AppWindowViewModel>();
            foreach (var row in rows)
            {
                // Undo must also skip a window the user moved elsewhere in the meantime.
                if (desktopOf(row.HWnd) == origin && row.IsOriginalWindowOpen &&
                    (origin == destination || move(row.HWnd, destination)))
                    moved.Add(row);
                else
                    failed.Add(row);
            }

            if (IsVisible)
            {
                LoadData(InitialFocus.NextItem);
                SelectFailedRows(failed);
            }
            ShowBatchStatus(origin == destination ? "Already here: {0} · Failed: {1}" :
                undo ? "Restored: {0} · Failed: {1}" : "Moved: {0} · Failed: {1}",
                moved.Count, failed.Count);
            if (origin == destination)
                return moved.Count;
            var retry = (undo ? failed : moved).ToArray();
            if (retry.Length > 0)
            {
                if (_undoTimer == null)
                {
                    _undoTimer = new DispatcherTimer { Interval = _batchTimer.Interval };
                    _undoTimer.Tick += (_, _) => ClearUndo();
                }
                _undoTimer.Stop();
                _undoDeadline = Environment.TickCount64 + (long)_undoTimer.Interval.TotalMilliseconds;
                _undoTimer.Start();
                _undoMove = undo
                    ? () => MoveBatch(retry, origin, destination, desktopOf, move, true)
                    : () => MoveBatch(retry, destination, origin, desktopOf, move, true);
                UndoMoveButton.Content = UiStrings.Get("Undo move");
                UndoMoveButton.Visibility = Visibility.Visible;
            }
            return moved.Count;
        }

        private void SelectFailedRows(IEnumerable<AppWindowViewModel> failed)
        {
            var keys = failed.Select(row => (row.HWnd, row.OriginalProcessId)).ToHashSet();
            if (keys.Count == 0)
                return;
            foreach (var list in _visibleListBoxes)
            {
                var matches = list.Items.Cast<AppWindowViewModel>()
                    .Where(row => keys.Contains((row.HWnd, row.OriginalProcessId))).ToArray();
                if (matches.Length == 0)
                    continue;
                list.SelectedItems.Clear();
                foreach (var row in matches)
                    list.SelectedItems.Add(row);
                SetActiveColumn(_listBoxes.IndexOf(list));
                break;
            }
        }

        private void ShowBatchStatus(string format, int succeeded, int failed)
        {
            if (_batchTimer == null)
            {
                _batchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                _batchTimer.Tick += (_, _) =>
                {
                    _batchTimer.Stop();
                    BatchStatus.Visibility = Visibility.Collapsed;
                };
            }
            // New feedback must neither cancel nor extend an earlier move's undo window.
            _batchTimer.Stop();
            BatchStatus.Text = string.Format(UiStrings.Get(format), succeeded, failed);
            BatchStatus.Visibility = Visibility.Visible;
            _batchTimer.Start();
        }

        private void ClearBatchStatus()
        {
            _batchTimer?.Stop();
            BatchStatus.Visibility = Visibility.Collapsed;
            ClearUndo();
        }

        private void ClearUndo()
        {
            _undoTimer?.Stop();
            _undoMove = null;
            UndoMoveButton.Visibility = Visibility.Collapsed;
        }

        private void UndoMove_Click(object sender, RoutedEventArgs e)
        {
            var undo = _undoMove;
            ClearUndo();
            if (Environment.TickCount64 < _undoDeadline)
                undo?.Invoke();
        }
    }
}
