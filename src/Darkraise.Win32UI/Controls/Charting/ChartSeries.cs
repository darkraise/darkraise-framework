namespace Darkraise.Win32UI.Controls.Charting;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// One named data series for <see cref="Chart"/>. Immutable snapshot —
/// replace the series (not its array) to change data, which is also what
/// drives the chart's update animation.
/// </summary>
public class ChartSeries
{
    public ChartSeries(string name, double[] values)
    {
        Name = name;
        Values = values;
        Points = [];
    }

    public ChartSeries(string name, (double X, double Y)[] points)
    {
        Name = name;
        Values = [];
        Points = points;
    }

    public string Name { get; }

    /// <summary>Category-indexed values (Line/Area/Bar/Pie).</summary>
    public double[] Values { get; }

    /// <summary>X/Y pairs for <see cref="Chart.ChartKind.Scatter"/>.</summary>
    public (double X, double Y)[] Points { get; }

    /// <summary>Explicit series color; null takes the theme palette slot.</summary>
    public Color? Color { get; init; }

    /// <summary>Per-series kind override (cartesian kinds only) — enables mixed charts.</summary>
    public Chart.ChartKind? Kind { get; init; }
}
