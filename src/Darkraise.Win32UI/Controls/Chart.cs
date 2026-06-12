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

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        PaintLegacySingleSeries(ctx, contentArea);
    }

    // Pre-upgrade rendering, fed from the model; replaced in Tasks 5-7.
    private void PaintLegacySingleSeries(IDrawingContext ctx, Rectangle contentArea)
    {
        double[] series = Series;
        if (series.Length < 2)
            return;
        double min = double.MaxValue,
            max = double.MinValue;
        foreach (var v in series)
        {
            if (v < min)
                min = v;
            if (v > max)
                max = v;
        }
        if (max == min)
            max = min + 1;

        int n = series.Length;
        float dx = contentArea.Width / (float)(n - 1);
        float Map(double v) => contentArea.Y + contentArea.Height - (float)((v - min) / (max - min) * contentArea.Height);

        var color = Tokens.Primary.Base;

        switch (Kind)
        {
            case ChartKind.Line:
            case ChartKind.Area:
                using (var path = ctx.CreatePath())
                {
                    path.MoveTo(contentArea.X, Map(series[0]));
                    for (int i = 1; i < n; i++)
                        path.LineTo(contentArea.X + i * dx, Map(series[i]));
                    if (Kind == ChartKind.Area)
                    {
                        path.LineTo(contentArea.X + (n - 1) * dx, contentArea.Y + contentArea.Height);
                        path.LineTo(contentArea.X, contentArea.Y + contentArea.Height);
                        path.CloseFigure();
                        ctx.FillPath(path, new Color(color.R, color.G, color.B, 40));
                    }
                    else
                    {
                        ctx.StrokePath(path, color, 2f, lineCap: 2);
                    }
                }
                break;
            case ChartKind.Bar:
                float barW = dx * 0.7f;
                for (int i = 0; i < n; i++)
                {
                    float bx = contentArea.X + i * dx - barW / 2f;
                    float by = Map(series[i]);
                    ctx.FillRectangle(bx, by, barW, contentArea.Y + contentArea.Height - by, color);
                }
                break;
        }
    }
}
