using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Screen = System.Windows.Forms.Screen;

namespace Switcheroo
{
    internal sealed class WindowPreview : Window
    {
        private IntPtr _thumbnail;
        private bool _minimized;

        internal WindowPreview()
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = ShowInTaskbar = Focusable = false;
            Topmost = true;
            SetResourceReference(BackgroundProperty, "WindowBackgroundBrush");
            SetResourceReference(ForegroundProperty, "PrimaryTextBrush");
            SourceInitialized += (_, _) =>
            {
                const int extendedStyle = -20, noActivate = 0x08000000, toolWindow = 0x80;
                var hwnd = new WindowInteropHelper(this).Handle;
                SetWindowLong(hwnd, extendedStyle, GetWindowLong(hwnd, extendedStyle) | noActivate | toolWindow);
            };
            Closed += (_, _) => ReleaseThumbnail();
        }

        internal void ShowFor(Window panel, AppWindowViewModel row, int width)
        {
            bool minimized = IsIconic(row.HWnd);
            if (IsVisible && _minimized == minimized) return;
            if (!IsVisible) Owner = panel;
            var area = Screen.FromHandle(new WindowInteropHelper(panel).Handle).WorkingArea;
            var scale = VisualTreeHelper.GetDpi(panel).DpiScaleX;
            var origin = panel.PointToScreen(new Point());
            double x = origin.X / scale, y = origin.Y / scale;
            double left = area.Left / scale, top = area.Top / scale;
            double right = area.Right / scale, bottom = area.Bottom / scale;
            double after = x + panel.ActualWidth + 6, below = y + panel.ActualHeight + 6;
            double sideSpace = Math.Max(right - after, x - left - 6);
            double verticalSpace = Math.Max(bottom - below, y - top - 6);
            bool beside = sideSpace >= width || (sideSpace >= 180 && sideSpace >= verticalSpace * 1.6);
            Width = Math.Min(width, beside ? sideSpace : right - left);
            double availableHeight = beside ? bottom - top : verticalSpace;
            if (availableHeight < 72 || Width < 120)
            {
                if (IsVisible) Hide();
                return;
            }
            ReleaseThumbnail();
            _minimized = minimized;

            var app = new TextBlock { Text = row.ProcessTitle, FontWeight = FontWeights.SemiBold };
            app.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
            var title = new TextBlock
            {
                Text = row.WindowTitle, TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight
            };
            title.LineHeight = Math.Ceiling(title.FontSize * 1.5);
            title.MaxHeight = title.LineHeight * 3;
            var labels = new StackPanel { Children = { app, title } };
            labels.Measure(new Size(Width - 24, double.PositiveInfinity));
            double caption = Math.Min(availableHeight, Math.Ceiling(labels.DesiredSize.Height) + 24);
            var image = new Border { Height = Math.Min(Width * 0.6, availableHeight - caption) };
            if (image.Height < 48 || minimized) image.Height = 0;
            Height = caption + image.Height;
            Content = new StackPanel
            {
                Margin = new Thickness(10),
                Children = { image, labels }
            };
            Left = beside ? (right - after >= Width ? after : x - Width - 6)
                          : Math.Clamp(x + (panel.ActualWidth - Width) / 2, left, Math.Max(left, right - Width));
            Top = beside ? Math.Clamp(y, top, Math.Max(top, bottom - Height))
                         : (bottom - below >= Height ? below : y - Height - 6);
            if (!IsVisible) Show();
            if (image.Height == 0) return;

            UpdateLayout();
            var hwnd = new WindowInteropHelper(this).Handle;
            if (DwmRegisterThumbnail(hwnd, row.HWnd, out _thumbnail) == 0 &&
                DwmQueryThumbnailSourceSize(_thumbnail, out var size) == 0 &&
                size.Width > 0 && size.Height > 0)
            {
                var start = image.PointToScreen(new Point()) - PointToScreen(new Point());
                var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
                var ratio = Math.Min(image.ActualWidth / size.Width, image.ActualHeight / size.Height) * dpi;
                int w = (int)(size.Width * ratio), h = (int)(size.Height * ratio);
                int dx = (int)(start.X + (image.ActualWidth * dpi - w) / 2);
                int dy = (int)(start.Y + (image.ActualHeight * dpi - h) / 2);
                var properties = new ThumbnailProperties
                {
                    Flags = 0x1 | 0x8, // DWM_TNP_RECTDESTINATION | DWM_TNP_VISIBLE
                    Destination = new NativeRect { Left = dx, Top = dy, Right = dx + w, Bottom = dy + h },
                    Visible = 1
                };
                if (DwmUpdateThumbnailProperties(_thumbnail, ref properties) == 0) return;
            }

            ReleaseThumbnail();
            image.Height = 0;
            Height = caption;
        }

        private void ReleaseThumbnail()
        {
            if (_thumbnail == IntPtr.Zero) return;
            DwmUnregisterThumbnail(_thumbnail);
            _thumbnail = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeSize { public int Width, Height; }

        [StructLayout(LayoutKind.Sequential)]
        private struct ThumbnailProperties
        {
            public int Flags;
            public NativeRect Destination, Source;
            public byte Opacity;
            public int Visible, ClientOnly;
        }

        [DllImport("user32.dll")]
        internal static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("dwmapi.dll")]
        private static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);
        [DllImport("dwmapi.dll")]
        private static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail, out NativeSize size);
        [DllImport("dwmapi.dll")]
        private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref ThumbnailProperties properties);
        [DllImport("dwmapi.dll")]
        private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    }
}
