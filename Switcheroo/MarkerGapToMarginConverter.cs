using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Switcheroo
{
    public sealed class MarkerGapToMarginConverter : IValueConverter
    {
        internal const int DefaultGap = 10;
        internal const int MaximumGap = 64;

        internal static bool IsValidGap(int gap) => gap is >= 0 and <= MaximumGap;

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            new Thickness(0, 0, value is int gap && IsValidGap(gap) ? gap : DefaultGap, 0);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }
}
