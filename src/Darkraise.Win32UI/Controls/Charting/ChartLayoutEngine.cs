namespace Darkraise.Win32UI.Controls.Charting;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Pure region math for <see cref="Chart"/>: legend band, axis bands, plot rect.</summary>
internal static class ChartLayoutEngine
{
    public const int SwatchSize = 12;

    // data.md §Chart Legend: swatch + SpacingXs + label, SpacingMd between items, SpacingSm
    // between the legend band and the plot.
    public static int SwatchGap => ThemeManager.Current.SpacingXs;
    public static int ItemSpacing => ThemeManager.Current.SpacingMd;
    public const int RowHeight = 20;
    public static int LegendGap => ThemeManager.Current.SpacingSm;
    public const int YBandPad = 8;
    public const int XBandPad = 6;

    internal readonly record struct LegendItem(string Name, Rectangle Rect, int Index);

    internal readonly record struct Result(Rectangle PlotRect, LegendItem[] LegendItems);

    /// <summary>
    /// Compute regions inside <paramref name="content"/>. Legend entries carry
    /// the caller's index space (series index for cartesian charts, slice index
    /// for pie) so unnamed series leave no positional drift.
    /// <paramref name="yLabelMaxWidth"/> is the widest left-band label
    /// (formatted ticks, or category names for horizontal bars; 0 when axes are
    /// hidden); <paramref name="measure"/> returns a legend name's text width.
    /// </summary>
    public static Result Compute(
        Rectangle content,
        (string Name, int Index)[] legendEntries,
        bool showLegend,
        bool showAxes,
        float yLabelMaxWidth,
        float labelLineHeight,
        Func<string, float> measure
    )
    {
        var items = System.Array.Empty<LegendItem>();
        int legendBand = 0;

        if (showLegend && legendEntries.Length > 0)
        {
            items = new LegendItem[legendEntries.Length];
            int x = content.X,
                y = content.Y;
            for (int i = 0; i < legendEntries.Length; i++)
            {
                int w = SwatchSize + SwatchGap + (int)MathF.Ceiling(measure(legendEntries[i].Name));
                // oversized names get a clipped hit rect rather than overflowing the chart
                w = Math.Min(w, content.Width);
                if (x > content.X && x + w > content.X + content.Width)
                {
                    x = content.X;
                    y += RowHeight;
                }
                items[i] = new LegendItem(legendEntries[i].Name, new Rectangle(x, y, w, RowHeight), legendEntries[i].Index);
                x += w + ItemSpacing;
            }
            legendBand = y - content.Y + RowHeight + LegendGap;
        }

        int yBand = showAxes ? (int)MathF.Ceiling(yLabelMaxWidth) + YBandPad : 0;
        int xBand = showAxes ? (int)MathF.Ceiling(labelLineHeight) + XBandPad : 0;

        var plot = new Rectangle(
            content.X + yBand,
            content.Y + legendBand,
            content.Width - yBand,
            content.Height - legendBand - xBand
        );
        return new Result(plot, items);
    }
}
