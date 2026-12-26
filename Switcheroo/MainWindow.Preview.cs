using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Switcheroo.Properties;

namespace Switcheroo
{
    public partial class MainWindow
    {
        private readonly DispatcherTimer _previewDelay = new DispatcherTimer(DispatcherPriority.Background);
        private AppWindowViewModel _previewTarget;
        private WindowPreview _preview;
        private Point? _previewPointer;
        private bool _previewPaused;

        private void InitializeWindowPreview()
        {
            _previewDelay.Tick += (_, _) =>
            {
                if (!CanPreview || _previewTarget?.IsOriginalWindowOpen != true)
                {
                    StopWindowPreview();
                    return;
                }

                // A source can close or minimize without another mouse or selection event.
                if (_preview == null)
                {
                    _previewDelay.Interval = TimeSpan.FromMilliseconds(250);
                    _preview = new WindowPreview();
                }
                _preview.ShowFor(this, _previewTarget, Math.Clamp(Settings.Default.WindowPreviewWidth, 200, 640));
                if (_preview?.IsVisible == false)
                    StopWindowPreview();
            };

            PreviewMouseMove += (_, e) =>
            {
                // Changing the layout under a stationary pointer must not override keyboard selection.
                var point = PointToScreen(e.GetPosition(this));
                if (_previewPointer == point) return;
                _previewPointer = point;
                foreach (var list in _visibleListBoxes)
                {
                    if (list.IsMouseOver && list.ContainerFromElement(e.OriginalSource as DependencyObject)
                        is ListBoxItem { Content: AppWindowViewModel row })
                    {
                        ScheduleWindowPreview(row);
                        return;
                    }
                }
                UpdateWindowPreview();
            };
            MouseLeave += (_, _) => UpdateWindowPreview();
            IsVisibleChanged += (_, _) =>
            {
                _previewPointer = null;
                if (!IsVisible) _previewPaused = false;
                UpdateWindowPreview();
            };
            Closed += (_, _) => StopWindowPreview();
        }

        private bool CanPreview => IsVisible && !_previewPaused && !TitleFormatter.Anonymize && Settings.Default.WindowPreviewEnabled;

        private void UpdateWindowPreview()
        {
            ScheduleWindowPreview(_activeColumnIndex >= 0 && _activeColumnIndex < _visibleListBoxes.Count
                ? _visibleListBoxes[_activeColumnIndex].SelectedItem as AppWindowViewModel : null);
        }

        private void ScheduleWindowPreview(AppWindowViewModel row)
        {
            if (row == null || !CanPreview)
            {
                StopWindowPreview();
                return;
            }
            if (ReferenceEquals(row, _previewTarget)) return;

            StopWindowPreview();
            _previewTarget = row;
            _previewDelay.Interval = TimeSpan.FromMilliseconds(Math.Clamp(Settings.Default.WindowPreviewDelay, 100, 2000));
            _previewDelay.Start();
        }

        private void StopWindowPreview()
        {
            _previewDelay.Stop();
            _previewTarget = null;
            _preview?.Close();
            _preview = null;
        }
    }
}
