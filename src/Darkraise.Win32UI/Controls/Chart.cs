namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Chart : Control
{
    public Chart()
    {
        UsesBoxModel = true;
    }

    public enum ChartKind
    {
        Line,
        Bar,
        Area,
        Scatter,
        Pie,
        Donut,
    }

    private readonly List<ChartSeries> _series = [];

    // Legend-toggled entries: series indices (cartesian) or slice indices (pie/donut).
    private readonly HashSet<int> _hidden = [];

    private ChartKind _kind = ChartKind.Line;
    private string[] _labels = [];
    private bool _stacked;
    private bool _horizontal;
    private bool _smooth;
    private bool _showPoints;
    private bool _showLegend = true;
    private bool _showGrid = true;
    private bool _showAxes = true;
    private double? _yMin;
    private double? _yMax;
    private Func<double, string>? _valueFormatter;
    private float _donutRatio = 0.6f;

    private static bool IsPieKind(ChartKind kind) => kind is ChartKind.Pie or ChartKind.Donut;

    public ChartKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value)
                return;
            bool wasPie = IsPieKind(_kind);
            _kind = value;
            if (wasPie != IsPieKind(value))
                _hidden.Clear(); // toggle indices change meaning across the pie/cartesian boundary
            OnDataChanged();
        }
    }

    /// <summary>Category labels for the X axis (and slice names for Pie/Donut).</summary>
    public string[] Labels
    {
        get => _labels;
        set
        {
            if (ReferenceEquals(_labels, value))
                return;
            _labels = value ?? [];
            OnDataChanged();
        }
    }

    public IReadOnlyList<ChartSeries> SeriesList => _series;

    public void AddSeries(ChartSeries series)
    {
        _series.Add(series);
        OnDataChanged();
    }

    public void RemoveSeries(string name)
    {
        if (_series.RemoveAll(s => s.Name == name) == 0)
            return;
        _hidden.Clear();
        OnDataChanged();
    }

    public void ClearSeries()
    {
        if (_series.Count == 0)
            return;
        _series.Clear();
        _hidden.Clear();
        OnDataChanged();
    }

    /// <summary>
    /// Single-series sugar (back-compat): assigning replaces the chart's data
    /// with one anonymous series; the legend auto-hides for it.
    /// </summary>
    public double[] Series
    {
        get => _series.Count > 0 ? _series[0].Values : [];
        set
        {
            _series.Clear();
            _hidden.Clear();
            if (value is { Length: > 0 })
                _series.Add(new ChartSeries("", value));
            OnDataChanged();
        }
    }

    public bool Stacked
    {
        get => _stacked;
        set
        {
            if (_stacked == value)
                return;
            _stacked = value;
            OnDataChanged();
        }
    }

    /// <summary>Bar charts only: categories run down the Y axis, values along X.</summary>
    public bool Horizontal
    {
        get => _horizontal;
        set
        {
            if (_horizontal == value)
                return;
            _horizontal = value;
            OnDataChanged();
        }
    }

    /// <summary>Line/Area: monotone cubic interpolation (no overshoot).</summary>
    public bool Smooth
    {
        get => _smooth;
        set
        {
            if (_smooth == value)
                return;
            _smooth = value;
            Invalidate();
        }
    }

    public bool ShowPoints
    {
        get => _showPoints;
        set
        {
            if (_showPoints == value)
                return;
            _showPoints = value;
            Invalidate();
        }
    }

    public bool ShowLegend
    {
        get => _showLegend;
        set
        {
            if (_showLegend == value)
                return;
            _showLegend = value;
            OnDataChanged();
        }
    }

    public bool ShowGrid
    {
        get => _showGrid;
        set
        {
            if (_showGrid == value)
                return;
            _showGrid = value;
            Invalidate();
        }
    }

    public bool ShowAxes
    {
        get => _showAxes;
        set
        {
            if (_showAxes == value)
                return;
            _showAxes = value;
            OnDataChanged();
        }
    }

    public double? YMin
    {
        get => _yMin;
        set
        {
            if (_yMin == value)
                return;
            _yMin = value;
            OnDataChanged();
        }
    }

    public double? YMax
    {
        get => _yMax;
        set
        {
            if (_yMax == value)
                return;
            _yMax = value;
            OnDataChanged();
        }
    }

    /// <summary>Formats axis tick labels and tooltip values.</summary>
    public Func<double, string>? ValueFormatter
    {
        get => _valueFormatter;
        set
        {
            if (_valueFormatter == value)
                return;
            _valueFormatter = value;
            Invalidate();
        }
    }

    /// <summary>Donut hole radius as a fraction of the pie radius.</summary>
    public float DonutRatio
    {
        get => _donutRatio;
        set
        {
            value = Math.Clamp(value, 0f, 0.9f);
            if (_donutRatio == value)
                return;
            _donutRatio = value;
            Invalidate();
        }
    }

    public bool Animate { get; set; } = true;

    private void OnDataChanged() => Invalidate();

    protected override BoxStyle ComputeBoxStyle() =>
        new() { Background = Tokens.Surface1, Radius = new CornerRadius(Tokens.RadiusLg) };

    // Resolved per paint: visible series with live palette colors and effective
    // kinds. Pie/donut legend toggles hide SLICES, not series, so the _hidden
    // filter only applies to cartesian kinds (the pie dispatch filters slices).
    private List<(ChartSeries Series, Color Color, ChartKind Kind)> ResolveVisible()
    {
        var palette = ChartColors.Get(ThemeManager.Accent, ThemeManager.Theme);
        bool filterHidden = !IsPieKind(Kind);
        var result = new List<(ChartSeries, Color, ChartKind)>();
        for (int i = 0; i < _series.Count; i++)
        {
            if (filterHidden && _hidden.Contains(i))
                continue;
            var s = _series[i];
            result.Add((s, s.Color ?? palette[i % palette.Length], s.Kind ?? Kind));
        }
        return result;
    }

    // Canonical pie slice view: _hidden holds SLICE indices for pie/donut.
    // Entries keep their original index for hover/tooltip/legend agreement.
    internal List<(int Index, string Name, double Value, Color Color)> VisibleSlices()
    {
        var slices = new List<(int, string, double, Color)>();
        if (_series.Count == 0)
            return slices;
        var palette = ChartColors.Get(ThemeManager.Accent, ThemeManager.Theme);
        var values = _series[0].Values;
        for (int i = 0; i < values.Length; i++)
        {
            if (_hidden.Contains(i))
                continue;
            string name = i < Labels.Length ? Labels[i] : $"#{i + 1}";
            slices.Add((i, name, values[i], palette[i % palette.Length]));
        }
        return slices;
    }

    // Legend entries carry the ORIGINAL index (series index for cartesian,
    // slice index for pie) so toggles, colors, and the keep-one-visible rule
    // all share one index space even when unnamed series leave gaps.
    internal (string Name, int Index)[] LegendEntries
    {
        get
        {
            if (IsPieKind(Kind))
                return [.. Labels.Select((l, i) => (l, i))];
            var entries = new List<(string, int)>();
            for (int i = 0; i < _series.Count; i++)
                if (_series[i].Name.Length > 0)
                    entries.Add((_series[i].Name, i));
            return [.. entries];
        }
    }

    private bool LegendVisible => ShowLegend && LegendEntries.Length >= (IsPieKind(Kind) ? 1 : 2);

    private string FormatValue(double v, double step) => ChartScale.FormatTick(v, step, _valueFormatter);

    internal ChartLayoutEngine.Result ComputeLayout(Rectangle content, ChartScale.Ticks ticks)
    {
        bool cartesianAxes = ShowAxes && !IsPieKind(Kind);
        float yLabelMax = 0f;
        if (cartesianAxes)
        {
            if (Horizontal)
            {
                // Horizontal bars draw CATEGORY labels in the left band.
                foreach (var label in Labels)
                    yLabelMax = MathF.Max(yLabelMax, Renderer.MeasureText(label, Tokens.FontSizeSm).Width);
            }
            else
            {
                for (int i = 0; i < ticks.Count; i++)
                {
                    var (w, _) = Renderer.MeasureText(FormatValue(ticks.At(i), ticks.Step), Tokens.FontSizeSm);
                    yLabelMax = MathF.Max(yLabelMax, w);
                }
            }
        }
        bool legendVisible = LegendVisible;
        return ChartLayoutEngine.Compute(
            content,
            legendVisible ? LegendEntries : [],
            legendVisible,
            cartesianAxes,
            yLabelMax,
            Tokens.FontSizeSm + 4,
            name => Renderer.MeasureText(name, Tokens.FontSizeSm).Width
        );
    }

    internal ChartScale.Ticks ComputeTicks(List<(ChartSeries Series, Color Color, ChartKind Kind)> visible)
    {
        bool anyBar = visible.Any(v => v.Kind == ChartKind.Bar);
        var (min, max) = ChartScale.Domain(
            visible.Select(v => v.Series).ToList(),
            includeZero: anyBar || Stacked, // spec: bars AND stacked clamp to zero
            stacked: Stacked,
            _yMin,
            _yMax
        );
        return ChartScale.NiceTicks(min, max);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var visible = ResolveVisible();
        if (visible.Count == 0)
            return;

        var ticks = ComputeTicks(visible);
        var layout = ComputeLayout(contentArea, ticks);
        PaintLegend(ctx, layout);

        // Axis/legend bands can exceed a very small content area; never hand
        // negative geometry to Direct2D.
        if (layout.PlotRect.Width <= 0 || layout.PlotRect.Height <= 0)
            return;

        if (IsPieKind(Kind))
        {
            PieChartRenderer.Render(
                ctx,
                layout.PlotRect,
                VisibleSlices(),
                Kind == ChartKind.Donut ? DonutRatio : 0f,
                1f, // Task 9 animates
                -1, // Task 8 hovers
                Tokens
            );
            return;
        }

        ChartScale.Ticks? xTicks = null;
        if (visible.Any(v => v.Kind == ChartKind.Scatter))
        {
            var (xMin, xMax) = ChartScale.XDomain(visible.Select(v => v.Series).ToList());
            xTicks = ChartScale.NiceTicks(xMin, xMax);
        }

        var frame = new CartesianChartRenderer.Frame
        {
            Plot = layout.PlotRect,
            Ticks = ticks,
            Labels = Labels,
            Visible = visible,
            Stacked = Stacked,
            Horizontal = Horizontal,
            Smooth = Smooth,
            ShowPoints = ShowPoints,
            ShowGrid = ShowGrid,
            ShowAxes = ShowAxes,
            Progress = 1f, // Task 9 animates
            HoveredCategory = -1, // Task 8 hovers
            XTicks = xTicks,
            Format = v => FormatValue(v, ticks.Step),
            Tokens = Tokens,
        };
        CartesianChartRenderer.Render(ctx, frame);
    }

    private void PaintLegend(IDrawingContext ctx, ChartLayoutEngine.Result layout)
    {
        if (layout.LegendItems.Length == 0)
            return;
        var palette = ChartColors.Get(ThemeManager.Accent, ThemeManager.Theme);
        bool pie = IsPieKind(Kind);
        foreach (var item in layout.LegendItems)
        {
            bool hidden = _hidden.Contains(item.Index);
            var color = palette[item.Index % palette.Length];
            if (!pie && item.Index < _series.Count)
                color = _series[item.Index].Color ?? color; // resolved series color by ORIGINAL index
            if (hidden)
                color = Tokens.ForegroundSubtle;
            var r = item.Rect;
            ctx.FillRoundedRect(
                r.X,
                r.Y + (r.Height - ChartLayoutEngine.SwatchSize) / 2f,
                ChartLayoutEngine.SwatchSize,
                ChartLayoutEngine.SwatchSize,
                3f,
                color
            );
            ctx.DrawText(
                item.Name,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                0,
                hidden ? Tokens.ForegroundSubtle : Tokens.ForegroundMuted,
                r.X + ChartLayoutEngine.SwatchSize + ChartLayoutEngine.SwatchGap,
                r.Y,
                r.Width,
                r.Height,
                hAlign: 0,
                vAlign: 1
            );
        }
    }
}
