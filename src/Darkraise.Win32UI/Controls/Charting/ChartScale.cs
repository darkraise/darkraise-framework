namespace Darkraise.Win32UI.Controls.Charting;

using System.Globalization;
using Darkraise.Win32UI.Theming;

/// <summary>Pure scale math for <see cref="Chart"/> — tick generation, domains, value mapping.</summary>
internal static class ChartScale
{
    internal readonly record struct Ticks(double Min, double Max, double Step)
    {
        public int Count => (int)Math.Round((Max - Min) / Step) + 1;

        public double At(int i) => Min + i * Step;
    }

    /// <summary>Nice-number ticks: step ∈ {1, 2, 5}·10^k chosen for 4-6 ticks covering [min, max].</summary>
    public static Ticks NiceTicks(double min, double max, int targetCount = 5)
    {
        if (min == max)
        {
            min -= 1;
            max += 1;
        }
        double rawStep = (max - min) / Math.Max(targetCount - 1, 1);
        double mag = Math.Pow(10, Math.Floor(Math.Log10(rawStep)));
        double norm = rawStep / mag;
        double step =
            norm < 1.5 ? 1
            : norm < 3 ? 2
            : norm < 7 ? 5
            : 10;
        step *= mag;
        double niceMin = Math.Floor(min / step) * step;
        double niceMax = Math.Ceiling(max / step) * step;
        return new Ticks(niceMin, niceMax, step);
    }

    /// <summary>
    /// Data domain across visible series. Bars/stacked clamp to include 0 with
    /// no headroom; stacked sums positive and negative contributions per
    /// category separately (the Chart.js rule); otherwise 5% of the data range
    /// is added on the side(s) away from zero. Explicit overrides always win.
    /// </summary>
    public static (double Min, double Max) Domain(
        IReadOnlyList<ChartSeries> visible,
        bool includeZero,
        bool stacked,
        double? yMin,
        double? yMax
    )
    {
        double min = double.MaxValue,
            max = double.MinValue;

        if (stacked)
        {
            int categories = 0;
            foreach (var s in visible)
                categories = Math.Max(categories, s.Values.Length);
            for (int c = 0; c < categories; c++)
            {
                double pos = 0,
                    neg = 0;
                foreach (var s in visible)
                {
                    if (c >= s.Values.Length)
                        continue;
                    double v = s.Values[c];
                    // Non-finite values are data gaps; skip them (Chart.js behaviour).
                    if (!double.IsFinite(v))
                        continue;
                    if (v >= 0)
                        pos += v;
                    else
                        neg += v;
                }
                min = Math.Min(min, neg);
                max = Math.Max(max, pos);
            }
        }
        else
        {
            foreach (var s in visible)
            {
                foreach (var v in s.Values)
                {
                    // Non-finite values are data gaps; skip them (Chart.js behaviour).
                    if (!double.IsFinite(v))
                        continue;
                    min = Math.Min(min, v);
                    max = Math.Max(max, v);
                }
                foreach (var (_, y) in s.Points)
                {
                    // Non-finite values are data gaps; skip them (Chart.js behaviour).
                    if (!double.IsFinite(y))
                        continue;
                    min = Math.Min(min, y);
                    max = Math.Max(max, y);
                }
            }
        }

        if (min == double.MaxValue)
        {
            min = 0;
            max = 1;
        }
        if (min == max)
        {
            min -= 1;
            max += 1;
        }

        if (includeZero)
        {
            min = Math.Min(min, 0);
            max = Math.Max(max, 0);
        }
        else
        {
            // 5% of the data range, only on the side(s) away from zero
            // (all-positive pads max, all-negative pads min, mixed pads both).
            double headroom = (max - min) * 0.05;
            if (max > 0)
                max += headroom;
            if (min < 0)
                min -= headroom;
        }

        if (yMin.HasValue)
            min = yMin.Value;
        if (yMax.HasValue)
            max = yMax.Value;
        return (min, max);
    }

    /// <summary>Map a value into pixel space; inverted=true for screen-Y (larger value = smaller y).</summary>
    public static float MapValue(double v, double min, double max, float plotStart, float plotSize, bool inverted)
    {
        double frac = (v - min) / (max - min);
        return inverted ? plotStart + plotSize - (float)(frac * plotSize) : plotStart + (float)(frac * plotSize);
    }

    /// <summary>Equal category slots; band = slot with inner padding for bar groups, center for points.</summary>
    [ThemeExempt(
        "innerPaddingFrac 0.2 is a dimensionless band-geometry ratio (fraction of the category slot reserved "
            + "around bar groups, a la Chart.js categoryPercentage) — plot math, not a px spacing; no token applies"
    )]
    public static (float Center, float BandStart, float BandWidth) CategoryBand(
        int index,
        int count,
        float plotStart,
        float plotWidth,
        float innerPaddingFrac = 0.2f
    )
    {
        float slot = plotWidth / Math.Max(count, 1);
        float start = plotStart + index * slot;
        float pad = slot * innerPaddingFrac / 2f;
        return (start + slot / 2f, start + pad, slot - pad * 2f);
    }

    /// <summary>Scatter X domain across visible series' points; empty → 0..1, equal → ±1.</summary>
    public static (double Min, double Max) XDomain(IReadOnlyList<ChartSeries> visible)
    {
        double min = double.MaxValue,
            max = double.MinValue;
        foreach (var s in visible)
        {
            foreach (var (x, _) in s.Points)
            {
                min = Math.Min(min, x);
                max = Math.Max(max, x);
            }
        }
        if (min == double.MaxValue)
        {
            min = 0;
            max = 1;
        }
        if (min == max)
        {
            min -= 1;
            max += 1;
        }
        return (min, max);
    }

    // Invariant culture: axis labels must not flip to comma decimals per locale
    // (the NumberInput/SvgPathParser precedent); locale-aware formatting goes
    // through the ValueFormatter callback.
    public static string FormatTick(double v, double step, Func<double, string>? formatter) =>
        formatter is not null ? formatter(v)
        : step >= 1 ? v.ToString("0", CultureInfo.InvariantCulture)
        : v.ToString("0.#", CultureInfo.InvariantCulture);
}
