namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static partial class View
{
    /// <summary>Creates a two-thumb range slider over [min, max] with the band set to [low, high].</summary>
    public static Controls.RangeSlider RangeSlider(double min, double max, double low, double high, double step = 1) =>
        new()
        {
            Min = min,
            Max = max,
            Step = step,
            Low = low,
            High = high,
        };
}
