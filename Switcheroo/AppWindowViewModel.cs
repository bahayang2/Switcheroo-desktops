using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using Switcheroo.Core;
using Switcheroo.Core.Highlighting;

namespace Switcheroo
{
    public class AppWindowViewModel : INotifyPropertyChanged, IWindowText
    {
        public AppWindowViewModel(AppWindow appWindow)
        {
            AppWindow = appWindow;
            OriginalProcessId = appWindow.ProcessId;
            IsMinimized = WindowPreview.IsIconic(appWindow.HWnd);
        }

        public AppWindow AppWindow { get; private set; }
        internal int OriginalProcessId { get; }
        public bool IsMinimized { get; }
        internal string Alias { get; set; }
        public string WindowAlias => TitleFormatter.Anonymize ? null : Alias;
        private bool _titleIncludesAlias;
        internal bool IsOriginalWindowOpen =>
            OriginalProcessId != 0 && AppWindow.Visible && AppWindow.ProcessId == OriginalProcessId;

        #region IWindowText Members

        public string WindowTitle
        {
            get { return AppWindow.Title; }
        }

        public string ProcessTitle
        {
            get { return AppWindow.ProcessTitle; }
        }

        #endregion

        #region Bindable properties

        public IntPtr HWnd
        {
            get { return AppWindow.HWnd; }
        }

        private bool _appKeyRead;
        private string _appKey;
        internal string AppKey
        {
            get
            {
                if (!_appKeyRead)
                {
                    _appKey = AppShortcuts.GetAppKey(AppWindow);
                    _appKeyRead = true;
                }
                return _appKey;
            }
        }

        private int? _shortcutDigit;
        internal int? WindowShortcut { get; set; }
        internal int? AppShortcut { get; set; }
        internal int? ShortcutDigit
        {
            get => _shortcutDigit;
            set
            {
                if (_shortcutDigit == value) return;
                _shortcutDigit = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShortcutLabel)));
            }
        }
        private string _jumpLabel;
        internal void SetJumpLabel(string text)
        {
            if (_jumpLabel == text) return;
            _jumpLabel = text;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShortcutLabel)));
        }

        public string ShortcutLabel => _jumpLabel ?? (ShortcutDigit is int slot ? AppShortcuts.GetLabel(slot) : null);

        private string _appGroupLabel;
        public string AppGroupLabel
        {
            get => _appGroupLabel;
            internal set
            {
                if (_appGroupLabel == value) return;
                _appGroupLabel = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AppGroupLabel)));
            }
        }

        internal bool AppPinned { get; set; }
        internal WindowMonitor Monitor { get; private set; }
        public string MonitorLabel { get; private set; }
        public string MonitorDescription => MonitorLabel == null ? null :
            string.Format(UiStrings.Get("Filter monitor {0} · {1} × {2} · {3}"), MonitorLabel,
                Monitor.Bounds.Width, Monitor.Bounds.Height,
                UiStrings.Get(Monitor.IsPrimary ? "Primary monitor" : "Secondary monitor"));

        internal void SetMonitor(WindowMonitor monitor, bool showLabel)
        {
            Monitor = monitor;
            MonitorLabel = showLabel ? monitor?.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        }

        internal bool WindowPinned { get; set; }
        private bool _isPinned;

        public bool IsPinned
        {
            get { return _isPinned; }
            internal set
            {
                if (_isPinned == value)
                    return;

                _isPinned = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPinned)));
            }
        }

        private string _formattedTitle;

        public string FormattedTitle
        {
            get { return _titleIncludesAlias || WindowAlias == null ? _formattedTitle : $"{WindowAlias} — {_formattedTitle}"; }
            set
            {
                _titleIncludesAlias = false;
                _formattedTitle = value;
                NotifyOfPropertyChange(() => FormattedTitle);
            }
        }

        internal void SetSearchTitle(string title)
        {
            _titleIncludesAlias = true;
            _formattedTitle = title;
            NotifyOfPropertyChange(() => FormattedTitle);
        }

        private string _formattedProcessTitle;

        public string FormattedProcessTitle
        {
            get { return _formattedProcessTitle; }
            set
            {
                if (_formattedProcessTitle == value) return;
                _formattedProcessTitle = value;
                NotifyOfPropertyChange(() => FormattedProcessTitle);
            }
        }

        private bool _isBeingClosed = false;

        public bool IsBeingClosed
        {
            get { return _isBeingClosed; }
            set
            {
                _isBeingClosed = value;
                NotifyOfPropertyChange(() => IsBeingClosed);
            }
        }

        // Highlighting support
        private Brush _highlightBackgroundBrush = Brushes.Transparent;
        public Brush HighlightBackgroundBrush
        {
            get { return _highlightBackgroundBrush; }
            set { _highlightBackgroundBrush = value; NotifyOfPropertyChange(() => HighlightBackgroundBrush); }
        }

        private Brush _highlightSolidBrush = Brushes.Transparent;
        public Brush HighlightSolidBrush
        {
            get { return _highlightSolidBrush; }
            set { _highlightSolidBrush = value; NotifyOfPropertyChange(() => HighlightSolidBrush); }
        }

        private Brush _highlightBorderBrush = Brushes.Transparent;
        public Brush HighlightBorderBrush
        {
            get { return _highlightBorderBrush; }
            set { _highlightBorderBrush = value; NotifyOfPropertyChange(() => HighlightBorderBrush); }
        }

        private System.Windows.Thickness _highlightBorderThickness = new System.Windows.Thickness(0);
        public System.Windows.Thickness HighlightBorderThickness
        {
            get { return _highlightBorderThickness; }
            set { _highlightBorderThickness = value; NotifyOfPropertyChange(() => HighlightBorderThickness); }
        }

        private string _marker;
        public string Marker
        {
            get { return _marker; }
            set { _marker = value; NotifyOfPropertyChange(() => Marker); }
        }

        public void ApplyHighlight(HighlightRule rule, bool notify = true)
        {
            // Default values
            Brush bg = Brushes.Transparent;
            Brush solid = Brushes.Transparent;
            Brush border = Brushes.Transparent;
            System.Windows.Thickness thickness = new System.Windows.Thickness(0);
            string marker = null;

            if (rule != null)
            {
                if (!string.IsNullOrEmpty(rule.ColorHex))
                {
                    try
                    {
                        var color = (Color)ColorConverter.ConvertFromString(rule.ColorHex);

                        if (color.A != 0)
                        {
                            // Transparent for normal state (matches Hex from ContextMenu which uses 0x40/64 alpha)
                            var b = new SolidColorBrush(Color.FromArgb(0x40, color.R, color.G, color.B));
                            b.Freeze();
                            bg = b;

                            // Solid for selected state (covers the system selection color)
                            var s = new SolidColorBrush(Color.FromArgb(0x80, color.R, color.G, color.B));
                            s.Freeze();
                            solid = s;

                            // Border to be Opaque (0xFF) so it is visible
                            var br = new SolidColorBrush(Color.FromArgb(0xFF, color.R, color.G, color.B));
                            br.Freeze();
                            border = br;
                            
                            thickness = new System.Windows.Thickness(1);
                        }
                    }
                    catch { }
                }
                marker = rule.Marker;
            }

            // Normalize empty string to null for UI triggers
            if (string.IsNullOrEmpty(marker)) 
                marker = null;

            if (notify)
            {
                HighlightBackgroundBrush = bg;
                HighlightSolidBrush = solid;
                HighlightBorderBrush = border;
                HighlightBorderThickness = thickness;
                Marker = marker;
            }
            else
            {
                _highlightBackgroundBrush = bg;
                _highlightSolidBrush = solid;
                _highlightBorderBrush = border;
                _highlightBorderThickness = thickness;
                _marker = marker;
            }
        }

        #endregion

        #region INotifyPropertyChanged Members

        public event PropertyChangedEventHandler PropertyChanged;

        private void NotifyOfPropertyChange<T>(Expression<Func<T>> property)
        {
            var handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(GetPropertyName(property)));
        }

        private string GetPropertyName<T>(Expression<Func<T>> property)
        {
            var lambda = (LambdaExpression) property;

            MemberExpression memberExpression;
            if (lambda.Body is UnaryExpression)
            {
                var unaryExpression = (UnaryExpression) lambda.Body;
                memberExpression = (MemberExpression) unaryExpression.Operand;
            }
            else
            {
                memberExpression = (MemberExpression) lambda.Body;
            }

            return memberExpression.Member.Name;
        }

        #endregion
    }
}
