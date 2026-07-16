namespace Darkraise.Win32UI.Controls.Charting;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Stateless painter for cartesian chart kinds. Receives resolved geometry and
/// data snapshots from <see cref="Chart"/> — no mutable state, no theme caching.
/// </summary>
internal static class CartesianChartRenderer
{
    internal sealed class Frame
    {
        public required Rectangle Plot { get; init; }
        public required ChartScale.Ticks Ticks { get; init; }
        public required string[] Labels { get; init; }
        public required IReadOnlyList<(ChartSeries Series, Color Color, Chart.ChartKind Kind)> Visible { get; init; }
        public required bool Stacked { get; init; }
        public required bool Horizontal { get; init; }
        public required bool Smooth { get; init; }
        public required bool ShowPoints { get; init; }
        public required bool ShowGrid { get; init; }
        public required bool ShowAxes { get; init; }
        public required float Progress { get; init; }
        public required int HoveredCategory { get; init; }
        public ChartScale.Ticks? XTicks { get; init; } // scatter numeric X scale

        // The scatter point currently animating its hover (the hovered one, or
        // the one retracting after the pointer left) and its eased 0..1 amount.
        public (int Series, int Point) ScatterHoverPoint { get; init; } = (-1, -1);
        public float ScatterHoverAmount { get; init; }
        public required Func<double, string> Format { get; init; }
        public required ThemeTokens Tokens { get; init; }
    }

    public static void Render(IDrawingContext ctx, Frame f)
    {
        if (f.ShowGrid)
            PaintGrid(ctx, f);

        // Column highlight for the hovered category's full slot (Chart.js /
        // recharts cursor band). Behind the data so bars/lines sit on top.
        if (f.HoveredCategory >= 0)
            PaintHoverBand(ctx, f);

        if (f.ShowAxes)
            PaintAxes(ctx, f);
        PaintBars(ctx, f);

        // Enter sweep: lines/areas/scatter reveal left-to-right by clipping the
        // plot to progress × width (bars instead scale from the baseline via
        // Progress inside PaintBars). SetClip nests inside the control clip.
        bool sweep = f.Progress < 1f;
        if (sweep)
            ctx.SetClip(f.Plot.X, f.Plot.Y, (int)MathF.Ceiling(f.Plot.Width * f.Progress), f.Plot.Height);
        PaintLinesAndAreas(ctx, f);
        PaintScatter(ctx, f);
        if (f.ShowPoints)
            PaintPointMarkers(ctx, f);
        if (sweep)
            ctx.ResetClip();

        // Crosshair ON TOP of the data — a bar at the hovered column would
        // otherwise hide a behind-the-bars line.
        if (f.HoveredCategory >= 0)
            PaintCrosshair(ctx, f);
    }

    // Faint full-slot wash behind the hovered column (vertical) or row
    // (horizontal). ForegroundMuted at low alpha reads on any surface.
    private static void PaintHoverBand(IDrawingContext ctx, Frame f)
    {
        int n = CategoryCount(f);
        if (n <= 0)
            return;
        var band = f.Tokens.ForegroundMuted.WithAlpha(28);
        if (f.Horizontal)
        {
            float slot = f.Plot.Height / (float)n;
            ctx.FillRectangle(f.Plot.X, f.Plot.Y + f.HoveredCategory * slot, f.Plot.Width, slot, band);
        }
        else
        {
            float slot = f.Plot.Width / (float)n;
            ctx.FillRectangle(f.Plot.X + f.HoveredCategory * slot, f.Plot.Y, slot, f.Plot.Height, band);
        }
    }

    // 1px ForegroundMuted line at the hovered column/row center, half-pixel
    // aligned so it stays crisp. Not Border — that blended into the gridlines.
    private static void PaintCrosshair(IDrawingContext ctx, Frame f)
    {
        int n = CategoryCount(f);
        var crosshair = f.Tokens.ForegroundMuted;
        if (f.Horizontal)
        {
            var (center, _, _) = ChartScale.CategoryBand(f.HoveredCategory, n, f.Plot.Y, f.Plot.Height);
            float cyp = MathF.Floor(center) + 0.5f;
            ctx.DrawLine(f.Plot.X, cyp, f.Plot.X + f.Plot.Width, cyp, crosshair, 1f);
        }
        else
        {
            var (center, _, _) = ChartScale.CategoryBand(f.HoveredCategory, n, f.Plot.X, f.Plot.Width);
            float cxp = MathF.Floor(center) + 0.5f;
            ctx.DrawLine(cxp, f.Plot.Y, cxp, f.Plot.Y + f.Plot.Height, crosshair, 1f);
        }
    }

    private static float MapY(Frame f, double v) =>
        ChartScale.MapValue(v, f.Ticks.Min, f.Ticks.Max, f.Plot.Y, f.Plot.Height, inverted: true);

    private static float MapX(Frame f, double v) =>
        ChartScale.MapValue(v, f.Ticks.Min, f.Ticks.Max, f.Plot.X, f.Plot.Width, inverted: false);

    private static float MapXTick(Frame f, double v) =>
        ChartScale.MapValue(v, f.XTicks!.Value.Min, f.XTicks.Value.Max, f.Plot.X, f.Plot.Width, inverted: false);

    private static void PaintGrid(IDrawingContext ctx, Frame f)
    {
        var color = f.Tokens.Border.WithAlpha(90);
        for (int i = 0; i < f.Ticks.Count; i++)
        {
            double v = f.Ticks.At(i);
            if (f.Horizontal)
            {
                float x = MathF.Floor(MapX(f, v)) + 0.5f;
                ctx.DrawLine(x, f.Plot.Y, x, f.Plot.Y + f.Plot.Height, color, 1f);
            }
            else
            {
                // Half-pixel alignment — integer-y 1px lines antialias into 2px.
                float y = MathF.Floor(MapY(f, v)) + 0.5f;
                ctx.DrawLine(f.Plot.X, y, f.Plot.X + f.Plot.Width, y, color, 1f);
            }
        }

        // Scatter: vertical gridlines at the numeric X ticks.
        if (f.XTicks is { } xt)
        {
            for (int i = 0; i < xt.Count; i++)
            {
                float x = MathF.Floor(MapXTick(f, xt.At(i))) + 0.5f;
                ctx.DrawLine(x, f.Plot.Y, x, f.Plot.Y + f.Plot.Height, color, 1f);
            }
        }
    }

    private static void PaintAxes(IDrawingContext ctx, Frame f)
    {
        var t = f.Tokens;
        var muted = t.ForegroundMuted;

        // 1px baselines on the half-pixel, full-alpha Border (vs the alpha-90
        // gridlines). Bottom edge floors inward so the line stays inside the plot;
        // the same two edges apply in Horizontal mode (value axis bottom,
        // category axis left), so no swap logic is needed.
        float baseBottom = MathF.Floor(f.Plot.Y + f.Plot.Height) - 0.5f;
        float baseLeft = MathF.Floor(f.Plot.X) + 0.5f;
        ctx.DrawLine(f.Plot.X, baseBottom, f.Plot.X + f.Plot.Width, baseBottom, t.Border, 1f);
        ctx.DrawLine(baseLeft, f.Plot.Y, baseLeft, f.Plot.Y + f.Plot.Height, t.Border, 1f);

        // Value tick labels
        for (int i = 0; i < f.Ticks.Count; i++)
        {
            double v = f.Ticks.At(i);
            string label = f.Format(v);
            if (f.Horizontal)
            {
                float x = MapX(f, v);
                ctx.DrawText(
                    label,
                    t.FontFamily,
                    t.FontSizeSm,
                    0,
                    muted,
                    x - 30,
                    f.Plot.Y + f.Plot.Height + 3,
                    60,
                    t.FontSizeSm + 4,
                    hAlign: 1,
                    vAlign: 0
                );
            }
            else
            {
                float y = MapY(f, v);
                ctx.DrawText(
                    label,
                    t.FontFamily,
                    t.FontSizeSm,
                    0,
                    muted,
                    f.Plot.X - 200 - ChartLayoutEngine.YBandPad,
                    y - 8,
                    200,
                    16,
                    hAlign: 2,
                    vAlign: 1
                );
            }
        }

        // Scatter: numeric X tick labels along the bottom band.
        if (f.XTicks is { } xTicks)
        {
            float xSlot = f.Plot.Width / Math.Max(xTicks.Count - 1, 1);
            float maxW = 0f;
            for (int i = 0; i < xTicks.Count; i++)
                maxW = MathF.Max(
                    maxW,
                    ctx.MeasureText(ChartScale.FormatTick(xTicks.At(i), xTicks.Step, null), t.FontFamily, t.FontSizeSm, 0).Width
                );
            bool skipX = maxW > xSlot;
            for (int i = 0; i < xTicks.Count; i++)
            {
                if (skipX && i % 2 == 1)
                    continue;
                float x = MapXTick(f, xTicks.At(i));
                ctx.DrawText(
                    ChartScale.FormatTick(xTicks.At(i), xTicks.Step, null),
                    t.FontFamily,
                    t.FontSizeSm,
                    0,
                    muted,
                    x - 30,
                    f.Plot.Y + f.Plot.Height + 3,
                    60,
                    t.FontSizeSm + 4,
                    hAlign: 1,
                    vAlign: 0
                );
            }
        }

        // Category labels — skip every other when the labels cannot fit their
        // slots (measured width vs band width; line height vs band height when
        // the bands run vertically).
        int n = CategoryCount(f);
        int labelCount = Math.Min(n, f.Labels.Length);
        if (labelCount == 0)
            return;
        float slot = (f.Horizontal ? f.Plot.Height : f.Plot.Width) / Math.Max(n, 1);
        bool skip;
        if (f.Horizontal)
        {
            skip = t.FontSizeSm + 4 > slot;
        }
        else
        {
            float maxLabelW = 0f;
            for (int c = 0; c < labelCount; c++)
                maxLabelW = MathF.Max(maxLabelW, ctx.MeasureText(f.Labels[c], t.FontFamily, t.FontSizeSm, 0).Width);
            skip = maxLabelW > slot;
        }
        for (int c = 0; c < labelCount; c++)
        {
            if (skip && c % 2 == 1)
                continue;
            if (f.Horizontal)
            {
                var (center, _, _) = ChartScale.CategoryBand(c, n, f.Plot.Y, f.Plot.Height);
                ctx.DrawText(
                    f.Labels[c],
                    t.FontFamily,
                    t.FontSizeSm,
                    0,
                    muted,
                    f.Plot.X - 200 - ChartLayoutEngine.YBandPad,
                    center - 8,
                    200,
                    16,
                    hAlign: 2,
                    vAlign: 1
                );
            }
            else
            {
                var (center, _, _) = ChartScale.CategoryBand(c, n, f.Plot.X, f.Plot.Width);
                ctx.DrawText(
                    f.Labels[c],
                    t.FontFamily,
                    t.FontSizeSm,
                    0,
                    muted,
                    center - 40,
                    f.Plot.Y + f.Plot.Height + 3,
                    80,
                    t.FontSizeSm + 4,
                    hAlign: 1,
                    vAlign: 0
                );
            }
        }
    }

    internal static int CategoryCount(Frame f)
    {
        int n = f.Labels.Length;
        foreach (var (s, _, _) in f.Visible)
            n = Math.Max(n, s.Values.Length);
        return n;
    }

    private static void PaintBars(IDrawingContext ctx, Frame f)
    {
        var barSeries = new List<(ChartSeries Series, Color Color)>();
        foreach (var (s, color, kind) in f.Visible)
            if (kind == Chart.ChartKind.Bar)
                barSeries.Add((s, color));
        if (barSeries.Count == 0)
            return;

        int n = CategoryCount(f);
        float radius = f.Tokens.RadiusSm; // clamped to barW/2 per segment below

        for (int c = 0; c < n; c++)
        {
            var (_, bandStart, bandWidth) = f.Horizontal
                ? ChartScale.CategoryBand(c, n, f.Plot.Y, f.Plot.Height)
                : ChartScale.CategoryBand(c, n, f.Plot.X, f.Plot.Width);

            if (f.Stacked)
            {
                // Round the outermost PAINTED segment: the last series may have
                // no value for this category and gets skipped below.
                int lastWithValue = -1;
                for (int si = 0; si < barSeries.Count; si++)
                    if (c < barSeries[si].Series.Values.Length)
                        lastWithValue = si;
                double posAcc = 0,
                    negAcc = 0;
                for (int si = 0; si < barSeries.Count; si++)
                {
                    var (s, color) = barSeries[si];
                    if (c >= s.Values.Length)
                        continue;
                    double v = s.Values[c] * f.Progress;
                    double from = v >= 0 ? posAcc : negAcc;
                    double to = from + v;
                    if (v >= 0)
                        posAcc = to;
                    else
                        negAcc = to;
                    bool outermost = si == lastWithValue;
                    PaintBarSegment(ctx, f, bandStart, bandWidth, from, to, color, outermost ? radius : 0f);
                }
            }
            else
            {
                float groupGap = f.Tokens.SpacingXs;
                float each = (bandWidth - groupGap * (barSeries.Count - 1)) / barSeries.Count;
                for (int si = 0; si < barSeries.Count; si++)
                {
                    var (s, color) = barSeries[si];
                    if (c >= s.Values.Length)
                        continue;
                    double v = s.Values[c] * f.Progress;
                    float start = bandStart + si * (each + groupGap);
                    PaintBarSegment(ctx, f, start, each, 0, v, color, radius);
                }
            }
        }

        void PaintBarSegment(
            IDrawingContext c2,
            Frame fr,
            float bandStart,
            float bandWidth,
            double from,
            double to,
            Color color,
            float r
        )
        {
            // Spec: corner radius = min(Tokens.RadiusSm, barW/2).
            float r2 = MathF.Min(r, bandWidth / 2f);
            if (fr.Horizontal)
            {
                float x0 = MapX(fr, from),
                    x1 = MapX(fr, to);
                float left = MathF.Min(x0, x1),
                    w = MathF.Max(MathF.Abs(x1 - x0), to != from ? 1f : 0f);
                if (w <= 0)
                    return;
                c2.FillRoundedRectSides(
                    left,
                    bandStart,
                    w,
                    bandWidth,
                    r2,
                    color,
                    roundLeft: to < from && r2 > 0,
                    roundRight: to >= from && r2 > 0
                );
            }
            else
            {
                float y0 = MapY(fr, from),
                    y1 = MapY(fr, to);
                float top = MathF.Min(y0, y1),
                    h = MathF.Max(MathF.Abs(y1 - y0), to != from ? 1f : 0f);
                if (h <= 0)
                    return;
                c2.FillRoundedRectTopBottom(
                    bandStart,
                    top,
                    bandWidth,
                    h,
                    r2,
                    color,
                    roundTop: to >= from && r2 > 0,
                    roundBottom: to < from && r2 > 0
                );
            }
        }
    }

    private static void PaintLinesAndAreas(IDrawingContext ctx, Frame f)
    {
        int n = CategoryCount(f);
        if (n < 2)
            return;
        float baseline = MapY(f, Math.Max(f.Ticks.Min, 0));

        // Stacked areas accumulate; plain lines/areas draw independently.
        var running = new double[n];
        foreach (var (s, color, kind) in f.Visible)
        {
            if (kind is not (Chart.ChartKind.Line or Chart.ChartKind.Area))
                continue;
            int count = Math.Min(n, s.Values.Length);
            if (count < 2)
                continue;

            var xs = new float[count];
            var ys = new double[count];
            for (int i = 0; i < count; i++)
            {
                var (center, _, _) = ChartScale.CategoryBand(i, n, f.Plot.X, f.Plot.Width);
                xs[i] = center;
                double v = s.Values[i];
                ys[i] = kind == Chart.ChartKind.Area && f.Stacked ? running[i] + v : v;
            }

            using var path = ctx.CreatePath();
            EmitCurve(path, f, xs, ys, count);

            if (kind == Chart.ChartKind.Area)
            {
                if (f.Stacked)
                {
                    // close along the previous cumulative curve, right-to-left
                    for (int i = count - 1; i >= 0; i--)
                        path.LineTo(xs[i], MapY(f, running[i]));
                }
                else
                {
                    path.LineTo(xs[count - 1], baseline);
                    path.LineTo(xs[0], baseline);
                }
                path.CloseFigure();
                ctx.FillPath(path, color.WithAlpha(40));

                using var line = ctx.CreatePath();
                EmitCurve(line, f, xs, ys, count);
                ctx.StrokePath(line, color, 2f, lineCap: 2, lineJoin: 2);

                if (f.Stacked)
                    for (int i = 0; i < count; i++)
                        running[i] = ys[i];
            }
            else
            {
                ctx.StrokePath(path, color, 2f, lineCap: 2, lineJoin: 2);
            }
        }
    }

    private static void EmitCurve(IPathBuilder path, Frame f, float[] xs, double[] ys, int count)
    {
        path.MoveTo(xs[0], MapY(f, ys[0]));
        if (!f.Smooth)
        {
            for (int i = 1; i < count; i++)
                path.LineTo(xs[i], MapY(f, ys[i]));
            return;
        }
        var m = ChartSmoothing.MonotoneTangents(ys);
        for (int i = 1; i < count; i++)
        {
            float dx = xs[i] - xs[i - 1];
            float c1x = xs[i - 1] + dx / 3f;
            float c1y = MapY(f, ys[i - 1] + m[i - 1] / 3f);
            float c2x = xs[i] - dx / 3f;
            float c2y = MapY(f, ys[i] - m[i] / 3f);
            path.BezierTo(c1x, c1y, c2x, c2y, xs[i], MapY(f, ys[i]));
        }
    }

    private static void PaintScatter(IDrawingContext ctx, Frame f)
    {
        if (f.XTicks is not { } xt)
            return;
        int si = -1;
        foreach (var (s, color, kind) in f.Visible)
        {
            si++; // index into Visible — must match Chart's scatter hit-test space
            if (kind != Chart.ChartKind.Scatter)
                continue;
            for (int pi = 0; pi < s.Points.Length; pi++)
            {
                var (x, y) = s.Points[pi];
                float px = ChartScale.MapValue(x, xt.Min, xt.Max, f.Plot.X, f.Plot.Width, inverted: false);
                float py = MapY(f, y);
                float amt = (si, pi) == f.ScatterHoverPoint ? f.ScatterHoverAmount : 0f;
                DrawScatterMarker(ctx, f, px, py, color, amt);
            }
        }
    }

    // Scatter dot: 2px Surface1 ring behind a fill that grows 6 -> 12px with the
    // eased hover amount, plus a 2px Foreground highlight border fading in on top.
    private static void DrawScatterMarker(IDrawingContext ctx, Frame f, float x, float y, Color color, float amt)
    {
        amt = Math.Clamp(amt, 0f, 1f);
        float size = 6f + 6f * amt;
        ctx.FillEllipse(x - size / 2 - 2, y - size / 2 - 2, size + 4, size + 4, f.Tokens.Surface1);
        ctx.FillEllipse(x - size / 2, y - size / 2, size, size, color);
        if (amt > 0f)
            ctx.DrawEllipse(x - size / 2, y - size / 2, size, size, f.Tokens.Foreground.WithAlpha((byte)(amt * 255f)), 2f);
    }

    private static void PaintPointMarkers(IDrawingContext ctx, Frame f)
    {
        int n = CategoryCount(f);
        foreach (var (s, color, kind) in f.Visible)
        {
            if (kind is not (Chart.ChartKind.Line or Chart.ChartKind.Area))
                continue;
            for (int i = 0; i < Math.Min(n, s.Values.Length); i++)
            {
                var (center, _, _) = ChartScale.CategoryBand(i, n, f.Plot.X, f.Plot.Width);
                float y = MapY(f, s.Values[i]);
                DrawMarker(ctx, f, center, y, color, i == f.HoveredCategory);
            }
        }
    }

    // Shared marker: 2px Surface1 ring behind a 6px fill (8px when hovered).
    private static void DrawMarker(IDrawingContext ctx, Frame f, float x, float y, Color color, bool hovered)
    {
        float size = hovered ? 8f : 6f;
        ctx.FillEllipse(x - size / 2 - 2, y - size / 2 - 2, size + 4, size + 4, f.Tokens.Surface1);
        ctx.FillEllipse(x - size / 2, y - size / 2, size, size, color);
    }
}
