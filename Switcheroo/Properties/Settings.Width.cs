namespace Switcheroo.Properties
{
    internal sealed partial class Settings
    {
        internal const double DefaultMaxPanelWidthPercent = 200.0 / 3;

        internal static bool IsPanelWidthPercentValid(double percent)
        {
            return percent == 0 || (percent >= 20 && percent <= 100);
        }

        internal static double CalculatePanelWidthLimit(double workAreaWidth, double percent)
        {
            if (!IsPanelWidthPercentValid(percent))
                percent = DefaultMaxPanelWidthPercent;

            return workAreaWidth * (percent / 100);
        }
    }
}
