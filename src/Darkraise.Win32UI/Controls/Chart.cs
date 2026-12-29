namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Chart : Control, IFrameTickable
{
    internal override bool AllowsPaintCulling => false;

    public Chart()
    {
        UsesBoxModel = true;
        // D-5 (data.md keyboard): "Tab focuses the chart" — every hover affordance below has a
        // keyboard twin driving the SAME state, so the crosshair/tooltip render identically.
        Focusable = true;
        // Breathing room between the rounded surface and the painted content
        // (legend, axis labels, plot) — Chart.js / recharts reserve a similar
        // inset. Overridable via Padding (set to zero for a flush layout).
        BindTokens(t =>
        {
            if (Padding == _defaultPadding)
                Padding = _defaultPadding = new Padding(t.SpacingMd);
        });
        _durationMs = EnterDurationMs;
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

    private Padding _defaultPadding;
    private readonly List<ChartSeries> _series = [];

    // Legend-toggled entries: series indices (cartesian) or slice indices (pie/donut).
    private readonly HashSet<int> _hidden = [];

    private ChartKind _kind = ChartKind.Line;
    private string[] _labels = [];
    private Color?[]? _sliceColors;
    private bool _stacked;
    private bool _horizontal;
    private bool _smooth;
    private bool _showPoints;
    private bool _showLegend = true;
    private bool _showLegendValues;
    private bool _showGrid = true;
    private bool _showAxes = true;
    private bool _showCenterTotal;
    private string _centerCaption = "";
    private double? _yMin;
    private double? _yMax;
    private Func<double, string>? _valueFormatter;
    private float _donutRatio = 0.6f;

    /// <summary>Raised with the ORIGINAL slice index when a pie or donut slice is clicked, or
    /// Enter is pressed on the slice the keyboard crosshair rests on.</summary>
    public event Action<int>? SliceActivated;

    private int _hoveredCategory = -1;
    private int _hoveredSlice = -1; // ORIGINAL slice index (pie/donut)
    private int _hoveredLegend = -1;
    private int _pressedLegend = -1; // legend item held down (D-13 pressed state)
    private (int Series, int Point) _hoveredScatter = (-1, -1); // index into ResolveVisible + point index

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

    /// <summary>
    /// Per-slice color overrides for Pie/Donut, aligned to <see cref="Labels"/> by index.
    /// A null entry (or an index past the list's end) falls back to that slice's
    /// <see cref="Theming.ThemeTokens.ChartColors"/> palette slot. Ignored by cartesian
    /// kinds, which color per series (<see cref="ChartSeries.Color"/>).
    /// </summary>
    public Color?[]? SliceColors
    {
        get => _sliceColors;
        set
        {
            if (ReferenceEquals(_sliceColors, value))
                return;
            _sliceColors = value;
            Invalidate();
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

    private bool _isBusy;
    private float _skeletonPulse;

    /// <summary>
    /// data.md Chart Busy row: the plot swaps to a skeleton — gridlines plus <c>Surface2</c> pulse
    /// blocks where the bars/lines would be — and the legend hides while the data loads. The pulse
    /// follows the Skeleton control's curve (static under reduced motion). Hover/crosshair
    /// foreground is suppressed over the skeleton.
    /// </summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value)
                return;
            _isBusy = value;
            if (value && MotionSettings.AnimationsEnabled && IsVisualNode && OwnerWindow?.FrameScheduler is not null)
                EnsureScheduler();
            // Not busy: Tick's aggregate-settle check drops the registration once the pulse
            // stops reporting activity.
            Invalidate();
        }
    }

    /// <summary>Pie/Donut only: append each slice's value to its legend label.</summary>
    public bool ShowLegendValues
    {
        get => _showLegendValues;
        set
        {
            if (_showLegendValues == value)
                return;
            _showLegendValues = value;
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

    /// <summary>Donut only: draw the sum of the visible slice values in the hole.</summary>
    public bool ShowCenterTotal
    {
        get => _showCenterTotal;
        set
        {
            if (_showCenterTotal == value)
                return;
            _showCenterTotal = value;
            Invalidate();
        }
    }

    /// <summary>Donut center caption rendered in muted text beneath the total (e.g. "Total").</summary>
    public string CenterCaption
    {
        get => _centerCaption;
        set
        {
            if (_centerCaption == value)
                return;
            _centerCaption = value;
            Invalidate();
        }
    }

    public bool Animate { get; set; } = true;

    private float _progress = 1f;
    private bool _animating;
    private bool _hasAnimatedEnter;

    // data.md §Chart Motion: entrance build and scale/series re-interpolation both run the §7
    // expressive tempo; the token also zeroes them under reduced motion, which a const cannot.
    private static float EnterDurationMs => ThemeTokens.MotionExpressiveMs;
    private static float UpdateDurationMs => ThemeTokens.MotionExpressiveMs;
    private float _durationMs;
    private List<double[]>? _previousValues; // last settled data — shape-match baseline
    private List<double[]>? _lerpFrom; // active update-tween source (old values)

    // Per-slice hover amount (0..1) for pie/donut, eased toward 1 for the hovered
    // slice and 0 for the rest; drives the pop-out offset and highlight border.
    private float[] _sliceHover = [];

    // data.md §Chart Motion: slice hover offset / scatter point growth run the 150ms §7 state
    // tempo (a hover-driven ease, not a hover-fill fade — HoverOutMs is the wrong semantic home).
    private static float HoverDurationMs => ThemeTokens.MotionStateMs;

    // Scatter hover: a single eased amount for the point being emphasised
    // (_scatterHoverPoint = the hovered point, or the one retracting after the
    // pointer left); drives the dot's grow + highlight border.
    private float _scatterHoverT;
    private (int Series, int Point) _scatterHoverPoint = (-1, -1);

    private void OnDataChanged()
    {
        if (!Animate || _series.Count == 0)
        {
            _lerpFrom = null;
            CaptureSnapshot();
            Invalidate();
            return;
        }
        if (!_hasAnimatedEnter)
        {
            // The enter sweep arms at first paint; just track the data until then.
            CaptureSnapshot();
            Invalidate();
            return;
        }
        if (SnapshotShapesMatch())
        {
            // Update tween: _previousValues still holds the OLD values — point the
            // lerp at it and defer the snapshot to settle time (Tick) or the
            // snap path; capturing here would make the tween lerp new -> new.
            _lerpFrom = _previousValues;
            _durationMs = UpdateDurationMs;
            StartAnimation();
        }
        else
        {
            // Shape changed after the enter sweep ran — rerun it on the next paint.
            _lerpFrom = null;
            _hasAnimatedEnter = false;
            CaptureSnapshot();
        }
        Invalidate();
    }

    private bool SnapshotShapesMatch()
    {
        if (_previousValues is null || _previousValues.Count != _series.Count)
            return false;
        for (int i = 0; i < _series.Count; i++)
            if (_previousValues[i].Length != _series[i].Values.Length)
                return false;
        return true;
    }

    // Deep-copy: callers may mutate their arrays in place; the baseline must not follow.
    private void CaptureSnapshot() => _previousValues = _series.Select(s => s.Values.ToArray()).ToList();

    // Register with the window's frame scheduler if reachable and not already
    // registered. Shared by the enter/update tween and the pie hover easing —
    // both ride the same per-frame tick. RegisterContinuous dedupes.
    private void EnsureScheduler()
    {
        if (TickScheduler is not null)
            return;
        if (IsVisualNode && OwnerWindow?.FrameScheduler is { } scheduler)
        {
            TickScheduler = scheduler;
            scheduler.RegisterContinuous(this);
        }
    }

    private void StartAnimation()
    {
        if (IsVisualNode && OwnerWindow?.FrameScheduler is not null)
        {
            _progress = 0f;
            _animating = true;
            EnsureScheduler();
        }
        else
        {
            // No frame source — snap; never latch _animating with nothing to
            // tick it (the ToggleSwitch lesson). Snapping settles immediately.
            _progress = 1f;
            _lerpFrom = null;
            CaptureSnapshot();
        }
    }

    private void EnsureSliceHoverSize()
    {
        int n = _series.Count > 0 ? _series[0].Values.Length : 0;
        if (_sliceHover.Length != n)
            _sliceHover = new float[n];
    }

    private float SliceHoverTarget(int i) => i == _hoveredSlice ? 1f : 0f;

    private bool SliceHoverSettled()
    {
        for (int i = 0; i < _sliceHover.Length; i++)
            if (MathF.Abs(_sliceHover[i] - SliceHoverTarget(i)) > 0.0005f)
                return false;
        return true;
    }

    // Begin (or redirect) the pie hover transition: ease each slice toward its
    // target. With no frame source, snap — same fallback as StartAnimation.
    private void StartSliceHoverAnimation()
    {
        EnsureSliceHoverSize();
        if (IsVisualNode && OwnerWindow?.FrameScheduler is not null)
            EnsureScheduler();
        else
            for (int i = 0; i < _sliceHover.Length; i++)
                _sliceHover[i] = SliceHoverTarget(i);
    }

    private float ScatterHoverTarget() => _hoveredScatter != (-1, -1) ? 1f : 0f;

    private bool ScatterHoverSettled() => MathF.Abs(_scatterHoverT - ScatterHoverTarget()) <= 0.0005f;

    // Begin (or reverse) the scatter point hover transition: ease the active
    // point's amount toward its target. Snap with no frame source.
    private void StartScatterHoverAnimation()
    {
        if (IsVisualNode && OwnerWindow?.FrameScheduler is not null)
            EnsureScheduler();
        else
            _scatterHoverT = ScatterHoverTarget();
    }

    void IFrameTickable.OnFrameTick(float deltaMs) => Tick(deltaMs);

    private void Tick(float deltaMs)
    {
        if (_animating)
        {
            _progress = MathF.Min(1f, _progress + deltaMs / MathF.Max(MotionSettings.Clamp(_durationMs), 1f));
            if (_progress >= 1f)
            {
                _animating = false;
                _lerpFrom = null;
                CaptureSnapshot(); // the settled values become the next lerp baseline
            }
        }

        AdvanceSliceHover(deltaMs);
        AdvanceScatterHover(deltaMs);
        bool pulsing = TickSkeletonPulse(deltaMs);

        // Stay registered while the tween, any hover transition, or the busy pulse is live.
        if (!_animating && !pulsing && SliceHoverSettled() && ScatterHoverSettled())
        {
            TickScheduler?.UnregisterContinuous(this);
            TickScheduler = null;
        }
        Invalidate();
    }

    private bool TickSkeletonPulse(float deltaMs)
    {
        if (!_isBusy || !MotionSettings.AnimationsEnabled)
            return false;
        // The Skeleton control's cycle (2s); wrap keeps the phase bounded.
        _skeletonPulse += deltaMs / (float)SkeletonPulseCycle.TotalMilliseconds;
        if (_skeletonPulse >= 1f)
            _skeletonPulse -= 1f;
        return true;
    }

    private static readonly TimeSpan SkeletonPulseCycle = TimeSpan.FromSeconds(2);

    private void AdvanceSliceHover(float deltaMs)
    {
        float step = deltaMs / MotionSettings.Clamp(HoverDurationMs);
        for (int i = 0; i < _sliceHover.Length; i++)
        {
            float target = SliceHoverTarget(i);
            if (_sliceHover[i] < target)
                _sliceHover[i] = MathF.Min(target, _sliceHover[i] + step);
            else if (_sliceHover[i] > target)
                _sliceHover[i] = MathF.Max(target, _sliceHover[i] - step);
        }
    }

    private void AdvanceScatterHover(float deltaMs)
    {
        float step = deltaMs / MotionSettings.Clamp(HoverDurationMs);
        float target = ScatterHoverTarget();
        if (_scatterHoverT < target)
            _scatterHoverT = MathF.Min(target, _scatterHoverT + step);
        else if (_scatterHoverT > target)
            _scatterHoverT = MathF.Max(target, _scatterHoverT - step);
    }

    protected override void OnDisposing()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
        base.OnDisposing();
    }

    private static float Eased(float p)
    {
        p = Math.Clamp(p, 0f, 1f);
        return p * p * (3f - 2f * p);
    }

    // ── Test seams ──
    internal bool IsAnimatingForTests => _animating;
    internal bool HasAnimatedEnterForTests => _hasAnimatedEnter;

    internal void BeginEnterForTests()
    {
        _progress = 0f;
        _animating = true;
        _durationMs = EnterDurationMs;
    }

    internal void BeginUpdateForTests(List<double[]> from, float progress)
    {
        _lerpFrom = from;
        _animating = true;
        _progress = progress;
        _durationMs = UpdateDurationMs;
    }

    internal void TickForTests(float deltaMs) => Tick(deltaMs);

    internal float SliceHoverForTests(int originalIndex) =>
        originalIndex >= 0 && originalIndex < _sliceHover.Length ? _sliceHover[originalIndex] : 0f;

    // Set the hovered slice without snapping, so TickForTests can ease the
    // per-slice amounts (the headless OnMouseMove path snaps instead).
    internal void BeginSliceHoverForTests(int slice)
    {
        _hoveredSlice = slice;
        EnsureSliceHoverSize();
    }

    internal float ScatterHoverForTests => _scatterHoverT;

    // Set the hovered scatter point without snapping, so TickForTests can ease it.
    internal void BeginScatterHoverForTests((int Series, int Point) point)
    {
        _hoveredScatter = point;
        if (point != (-1, -1))
            _scatterHoverPoint = point;
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.Surface1,
            Radius = new CornerRadius(Tokens.RadiusLg),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };

    // Resolved per paint: visible series with live palette colors and effective
    // kinds; during an update tween the values are lerped old -> new. Pie/donut
    // legend toggles hide SLICES, not series, so the _hidden filter only
    // applies to cartesian kinds (the pie dispatch filters slices).
    private List<(ChartSeries Series, Color Color, ChartKind Kind)> ResolveVisible()
    {
        var palette = Tokens.ChartColors;
        bool filterHidden = !IsPieKind(Kind);
        bool lerping = _animating && _lerpFrom is { } from && LerpSourceMatches(from);
        // D-13 legend hover: the OTHER series dim to 30% opacity in the plot while a visible
        // legend entry is hovered (data.md legend states).
        bool dimOthers = filterHidden && _hoveredLegend >= 0 && !_hidden.Contains(_hoveredLegend);
        var result = new List<(ChartSeries, Color, ChartKind)>();
        for (int i = 0; i < _series.Count; i++)
        {
            if (filterHidden && _hidden.Contains(i))
                continue;
            var s = _series[i];
            if (lerping)
                s = LerpSeries(s, _lerpFrom![i], Eased(_progress));
            var color = s.Color ?? palette[i % palette.Length];
            if (dimOthers && i != _hoveredLegend)
                color = color.WithAlpha((byte)(color.A * 0.3f));
            result.Add((s, color, s.Kind ?? Kind));
        }
        return result;
    }

    private bool LerpSourceMatches(List<double[]> from)
    {
        if (from.Count != _series.Count)
            return false;
        for (int i = 0; i < _series.Count; i++)
            if (from[i].Length != _series[i].Values.Length)
                return false;
        return true;
    }

    private static ChartSeries LerpSeries(ChartSeries current, double[] from, float t)
    {
        var values = new double[current.Values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            // Non-finite endpoints are data gaps — snap to the target so NaN
            // never reaches pixel mapping (Domain already skips gaps).
            values[i] =
                double.IsFinite(from[i]) && double.IsFinite(current.Values[i])
                    ? from[i] + (current.Values[i] - from[i]) * t
                    : current.Values[i];
        }
        return new ChartSeries(current.Name, values) { Color = current.Color, Kind = current.Kind };
    }

    // Canonical pie slice view: _hidden holds SLICE indices for pie/donut.
    // Entries keep their original index for hover/tooltip/legend agreement.
    internal List<(int Index, string Name, double Value, Color Color)> VisibleSlices()
    {
        var slices = new List<(int, string, double, Color)>();
        if (_series.Count == 0)
            return slices;
        var values = _series[0].Values;
        // D-13 legend hover, pie form: the other slices dim to 30% while a visible entry is hovered.
        bool dimOthers = _hoveredLegend >= 0 && !_hidden.Contains(_hoveredLegend);
        for (int i = 0; i < values.Length; i++)
        {
            if (_hidden.Contains(i))
                continue;
            string name = i < Labels.Length ? Labels[i] : $"#{i + 1}";
            var color = ResolveSliceColor(i);
            if (dimOthers && i != _hoveredLegend)
                color = color.WithAlpha((byte)(color.A * 0.3f));
            slices.Add((i, name, values[i], color));
        }
        return slices;
    }

    // Single resolve site for a slice's color (plot, tooltip via VisibleSlices, and the
    // legend swatch, which resolves palette colors independently of VisibleSlices).
    private Color ResolveSliceColor(int index)
    {
        if (_sliceColors is { } overrides && index < overrides.Length && overrides[index] is { } color)
            return color;
        var palette = Tokens.ChartColors;
        return palette[index % palette.Length];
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

    private string FormatCount(double v) =>
        _valueFormatter is not null
            ? _valueFormatter(v)
            : v.ToString("#,##0.###", System.Globalization.CultureInfo.InvariantCulture);

    // Pie/Donut legend labels with the slice value appended (e.g. "Desktop  44"),
    // widening the legend item rects so ComputeLayout's wrapping stays in sync.
    private (string Name, int Index)[] DisplayLegendEntries()
    {
        var entries = LegendEntries;
        if (!ShowLegendValues || !IsPieKind(Kind) || _series.Count == 0)
            return entries;
        var values = _series[0].Values;
        for (int i = 0; i < entries.Length; i++)
            if (entries[i].Index < values.Length)
                entries[i] = ($"{entries[i].Name}  {FormatCount(values[entries[i].Index])}", entries[i].Index);
        return entries;
    }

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
                    yLabelMax = MathF.Max(yLabelMax, ThemeRenderer.MeasureText(label, Tokens.FontSizeSm).Width);
            }
            else
            {
                for (int i = 0; i < ticks.Count; i++)
                {
                    var (w, _) = ThemeRenderer.MeasureText(FormatValue(ticks.At(i), ticks.Step), Tokens.FontSizeSm);
                    yLabelMax = MathF.Max(yLabelMax, w);
                }
            }
        }
        bool legendVisible = LegendVisible;
        return ChartLayoutEngine.Compute(
            content,
            legendVisible ? DisplayLegendEntries() : [],
            legendVisible,
            cartesianAxes,
            yLabelMax,
            Tokens.FontSizeSm + 4,
            name => ThemeRenderer.MeasureText(name, Tokens.FontSizeSm).Width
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

    // Mirror the renderer's content-area inset (VisualTreeRenderer.ComputeContentArea)
    // so hit-testing and tooltip anchoring line up with the painted plot. The box
    // style carries no border, so only Padding insets.
    private Rectangle ContentAreaLocal() => new(Padding.Left, Padding.Top, Width - Padding.Horizontal, Height - Padding.Vertical);

    internal Rectangle[] LegendItemRectsForTests()
    {
        var layout = ComputeLayout(ContentAreaLocal(), ComputeTicks(ResolveVisible()));
        return layout.LegendItems.Select(i => i.Rect).ToArray();
    }

    internal Rectangle PlotRectForTests() => ComputeLayout(ContentAreaLocal(), ComputeTicks(ResolveVisible())).PlotRect;

    internal int HoveredSliceForTests => _hoveredSlice;
    internal int HoveredCategoryForTests => _hoveredCategory;
    internal int HoveredLegendForTests => _hoveredLegend;

    internal bool IsHiddenForTests(int index) => _hidden.Contains(index);

    private int HitTestLegend(int x, int y)
    {
        if (!LegendVisible)
            return -1;
        var layout = ComputeLayout(ContentAreaLocal(), ComputeTicks(ResolveVisible()));
        foreach (var item in layout.LegendItems)
        {
            var r = item.Rect;
            if (x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height)
                return item.Index;
        }
        return -1;
    }

    private int HitTestCategory(int x, int y, out Rectangle plot)
    {
        var ticks = ComputeTicks(ResolveVisible());
        var layout = ComputeLayout(ContentAreaLocal(), ticks);
        plot = layout.PlotRect;
        if (x < plot.X || x >= plot.X + plot.Width || y < plot.Y || y >= plot.Y + plot.Height)
            return -1;
        int n = Math.Max(Labels.Length, _series.Count > 0 ? _series.Max(s => s.Values.Length) : 0);
        if (n == 0)
            return -1;
        float pos = Horizontal ? y - plot.Y : x - plot.X;
        float size = Horizontal ? plot.Height : plot.Width;
        return Math.Clamp((int)(pos / (size / n)), 0, n - 1);
    }

    // Nearest mapped scatter point within 12px; indices match the renderer's
    // (Visible-list index, point index) space.
    private (int Series, int Point) HitTestScatterPoint(int x, int y)
    {
        var visible = ResolveVisible();
        var ticks = ComputeTicks(visible);
        var layout = ComputeLayout(ContentAreaLocal(), ticks);
        var (xMin, xMax) = ChartScale.XDomain(visible.Select(v => v.Series).ToList());
        var xTicks = ChartScale.NiceTicks(xMin, xMax);

        var best = (Series: -1, Point: -1);
        float bestDist = 12f * 12f;
        for (int si = 0; si < visible.Count; si++)
        {
            if (visible[si].Kind != ChartKind.Scatter)
                continue;
            var points = visible[si].Series.Points;
            for (int pi = 0; pi < points.Length; pi++)
            {
                float px = ChartScale.MapValue(
                    points[pi].X,
                    xTicks.Min,
                    xTicks.Max,
                    layout.PlotRect.X,
                    layout.PlotRect.Width,
                    inverted: false
                );
                float py = ChartScale.MapValue(
                    points[pi].Y,
                    ticks.Min,
                    ticks.Max,
                    layout.PlotRect.Y,
                    layout.PlotRect.Height,
                    inverted: true
                );
                float dx = px - x,
                    dy = py - y;
                float d = dx * dx + dy * dy;
                if (d < bestDist)
                {
                    bestDist = d;
                    best = (si, pi);
                }
            }
        }
        return best;
    }

    private int HitTestPieSlice(int x, int y)
    {
        if (!IsPieKind(Kind) || _series.Count == 0)
            return -1;
        // Hit-test the same filtered slice list the renderer paints, so
        // hidden slices occupy no angular space; result is the ORIGINAL index.
        var layout = ComputeLayout(ContentAreaLocal(), ComputeTicks(ResolveVisible()));
        return PieChartRenderer.HitTestSlice(
            layout.PlotRect,
            Kind == ChartKind.Donut ? DonutRatio : 0f,
            VisibleSlices().Select(s => (s.Index, s.Value)).ToList(),
            x,
            y
        );
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        int legend = HitTestLegend(x, y);
        int category = -1,
            slice = -1;
        var scatter = (Series: -1, Point: -1);
        if (legend < 0 && _series.Count > 0)
        {
            if (IsPieKind(Kind))
            {
                slice = HitTestPieSlice(x, y);
            }
            else if (Kind == ChartKind.Scatter)
            {
                scatter = HitTestScatterPoint(x, y);
            }
            else
            {
                category = HitTestCategory(x, y, out _);
            }
        }

        if (legend != _hoveredLegend || category != _hoveredCategory || slice != _hoveredSlice || scatter != _hoveredScatter)
        {
            bool sliceChanged = slice != _hoveredSlice;
            bool scatterChanged = scatter != _hoveredScatter;
            _hoveredLegend = legend;
            _hoveredCategory = category;
            _hoveredSlice = slice;
            _hoveredScatter = scatter;
            if (sliceChanged && IsPieKind(Kind))
                StartSliceHoverAnimation();
            if (scatterChanged && Kind == ChartKind.Scatter)
            {
                // A new point grows from base; a leaving point keeps its
                // animating identity so it can retract.
                if (scatter != (-1, -1) && scatter != _scatterHoverPoint)
                {
                    _scatterHoverPoint = scatter;
                    _scatterHoverT = 0f;
                }
                StartScatterHoverAnimation();
            }
            Invalidate();
        }
        Cursor = legend >= 0 ? CursorType.Hand : CursorType.Arrow;
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        ClearActiveState();
    }

    // The keyboard crosshair (D-5) drives the SAME state the mouse writes, so losing focus must
    // clear it exactly like the pointer leaving — otherwise a Tab-away leaves the band/tooltip
    // painted on an unfocused chart until the next mouse enter+leave.
    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        ClearActiveState();
    }

    // Shared by mouse-leave, focus loss, and Esc: returns true when anything was active.
    private bool ClearActiveState()
    {
        if (
            _hoveredLegend == -1
            && _hoveredCategory == -1
            && _hoveredSlice == -1
            && _hoveredScatter == (-1, -1)
            && _pressedLegend == -1
        )
            return false;

        bool wasSliceHovered = _hoveredSlice != -1;
        bool wasScatterHovered = _hoveredScatter != (-1, -1);
        _hoveredLegend = -1;
        _pressedLegend = -1;
        _hoveredCategory = -1;
        _hoveredSlice = -1;
        _hoveredScatter = (-1, -1);
        if (wasSliceHovered && IsPieKind(Kind))
            StartSliceHoverAnimation(); // retract the popped slice smoothly
        if (wasScatterHovered && Kind == ChartKind.Scatter)
            StartScatterHoverAnimation(); // shrink the dot back down smoothly
        Invalidate();
        return true;
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;
        int legend = HitTestLegend(x, y);
        if (legend < 0)
        {
            int slice = HitTestPieSlice(x, y);
            if (slice >= 0)
                SliceActivated?.Invoke(slice);
            return;
        }
        _pressedLegend = legend; // pressed fill, instant (data.md legend pressed); cleared on release/leave
        Invalidate();
        ToggleLegendEntry(legend);
    }

    // Shared by the legend click above and the keyboard Space (D-5).
    private void ToggleLegendEntry(int legend)
    {
        if (!_hidden.Remove(legend))
        {
            // Keep at least one entry visible — count visible entries by their
            // ORIGINAL indices (unnamed series leave gaps in the index space).
            if (LegendEntries.Count(e => !_hidden.Contains(e.Index)) <= 1)
                return;
            _hidden.Add(legend);
        }
        Invalidate();
    }

    // ── Keyboard (D-5, data.md): Left/Right move the crosshair through the same hover state the
    // mouse drives (so band/tooltip/slice-pop render identically); Home/End jump; Ctrl+Left/Right
    // cycle legend entries and Space toggles the current one; Esc clears. ──

    private const int VkEsc = 0x1B;
    private const int VkSpaceKey = 0x20;
    private const int VkEndKey = 0x23;
    private const int VkHomeKey = 0x24;
    private const int VkLeftKey = 0x25;
    private const int VkRightKey = 0x27;

    private int CategoryCount => _labels.Length > 0 ? _labels.Length : (_series.Count > 0 ? _series[0].Values.Length : 0);

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        return OnKeyDown(keyCode, InputState.IsKeyDown(0x11)); // VK_CONTROL
    }

    /// <summary>Test seam mirroring Slider's explicit-modifier overload: <c>GetKeyState</c> reads
    /// the real keyboard, which a headless test can't hold down.</summary>
    internal bool OnKeyDown(int keyCode, bool ctrl)
    {
        switch (keyCode)
        {
            case VkLeftKey when ctrl:
                return MoveLegendCursor(-1);
            case VkRightKey when ctrl:
                return MoveLegendCursor(+1);
            case VkSpaceKey when _hoveredLegend >= 0:
                ToggleLegendEntry(_hoveredLegend);
                return true;
            case VkReturn when _hoveredSlice >= 0 && IsPieKind(Kind):
                SliceActivated?.Invoke(_hoveredSlice);
                return true;
            case VkLeftKey:
                return MoveCrosshair(-1);
            case VkRightKey:
                return MoveCrosshair(+1);
            case VkHomeKey:
                return JumpCrosshair(first: true);
            case VkEndKey:
                return JumpCrosshair(first: false);
            case VkEsc:
                // Consume only when something was active — an idle chart lets the overlay
                // stack / bubble handle Esc. The shared clear retracts slice/scatter pops smoothly.
                return ClearActiveState();
        }
        return false;
    }

    private bool MoveCrosshair(int delta)
    {
        if (IsPieKind(Kind))
        {
            var slices = VisibleSlices();
            if (slices.Count == 0)
                return false;
            int pos = slices.FindIndex(s => s.Index == _hoveredSlice);
            int next = pos < 0 ? (delta > 0 ? 0 : slices.Count - 1) : Math.Clamp(pos + delta, 0, slices.Count - 1);
            SetHoveredSlice(slices[next].Index);
            return true;
        }
        if (Kind == ChartKind.Scatter)
            return false; // no category axis to walk — points are position-addressed

        int count = CategoryCount;
        if (count == 0)
            return false;
        _hoveredCategory =
            _hoveredCategory < 0 ? (delta > 0 ? 0 : count - 1) : Math.Clamp(_hoveredCategory + delta, 0, count - 1);
        Invalidate();
        return true;
    }

    private bool JumpCrosshair(bool first)
    {
        if (IsPieKind(Kind))
        {
            var slices = VisibleSlices();
            if (slices.Count == 0)
                return false;
            SetHoveredSlice(slices[first ? 0 : ^1].Index);
            return true;
        }
        if (Kind == ChartKind.Scatter)
            return false;

        int count = CategoryCount;
        if (count == 0)
            return false;
        _hoveredCategory = first ? 0 : count - 1;
        Invalidate();
        return true;
    }

    private void SetHoveredSlice(int sliceIndex)
    {
        if (_hoveredSlice == sliceIndex)
            return;
        _hoveredSlice = sliceIndex;
        StartSliceHoverAnimation();
        Invalidate();
    }

    private bool MoveLegendCursor(int delta)
    {
        var entries = LegendEntries;
        if (entries.Length == 0)
            return false;
        int pos = Array.FindIndex(entries, e => e.Index == _hoveredLegend);
        int next = pos < 0 ? (delta > 0 ? 0 : entries.Length - 1) : Math.Clamp(pos + delta, 0, entries.Length - 1);
        if (entries[next].Index != _hoveredLegend)
        {
            _hoveredLegend = entries[next].Index;
            Invalidate();
        }
        return true;
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (_pressedLegend != -1)
        {
            _pressedLegend = -1;
            Invalidate();
        }
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Enter animation arms at FIRST PAINT with data (spec: "first paint with
        // data"); a real window has a scheduler here, headless renders snap.
        if (Animate && !_hasAnimatedEnter && _series.Count > 0)
        {
            _hasAnimatedEnter = true;
            _durationMs = EnterDurationMs;
            _lerpFrom = null;

            // Inside an opening overlay this first paint IS the overlay's enter, so the sweep would
            // run underneath the container's own motion and read as the chart arriving separately.
            // Snap to the settled shape and let the overlay do the animating; a chart on an ordinary
            // page, or one whose data arrives later, still sweeps.
            if (IsInsideEnteringOverlay())
            {
                _progress = 1f;
                CaptureSnapshot();
            }
            else
            {
                StartAnimation();
            }
        }

        if (_isBusy)
        {
            PaintBusySkeleton(ctx, contentArea);
            return;
        }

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
            EnsureSliceHoverSize();
            PieChartRenderer.Render(
                ctx,
                layout.PlotRect,
                VisibleSlices(),
                Kind == ChartKind.Donut ? DonutRatio : 0f,
                _animating && _lerpFrom is null ? Eased(_progress) : 1f,
                i => i >= 0 && i < _sliceHover.Length ? _sliceHover[i] : 0f,
                Tokens
            );
            PaintDonutCenter(ctx, layout.PlotRect);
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
            Progress = _animating && _lerpFrom is null ? Eased(_progress) : 1f,
            HoveredCategory = _hoveredCategory,
            ScatterHoverPoint = _scatterHoverPoint,
            ScatterHoverAmount = _scatterHoverT,
            XTicks = xTicks,
            Format = v => FormatValue(v, ticks.Step),
            Tokens = Tokens,
        };
        CartesianChartRenderer.Render(ctx, frame);
    }

    // data.md Busy row: horizontal gridlines (1px BorderSubtle, the axes recipe) plus Surface2
    // pulse blocks where the plot would be; legend and axis labels hidden. The blocks read as a
    // bar silhouette — staggered heights so the skeleton doesn't look like data.
    private void PaintBusySkeleton(IDrawingContext ctx, Rectangle contentArea)
    {
        // Paint-time re-arm (Skeleton's pattern): covers late attach and reduced-motion flips.
        if (MotionSettings.AnimationsEnabled && IsVisualNode && OwnerWindow?.FrameScheduler is not null)
            EnsureScheduler();

        if (contentArea.Width <= 0 || contentArea.Height <= 0)
            return;

        const int gridlines = 4;
        for (int i = 0; i <= gridlines; i++)
        {
            float y = contentArea.Y + contentArea.Height * i / (float)gridlines;
            ctx.DrawLine(contentArea.X, y, contentArea.Right, y, Tokens.BorderSubtle, 1f);
        }

        float alpha = MotionSettings.AnimationsEnabled ? 0.75f + 0.25f * MathF.Cos(_skeletonPulse * MathF.PI * 2f) : 0.8f;
        var blockColor = Tokens.Surface2.WithAlpha((byte)(Tokens.Surface2.A * alpha));

        ReadOnlySpan<float> heights = [0.55f, 0.85f, 0.65f, 0.9f, 0.45f];
        int slot = contentArea.Width / heights.Length;
        float blockW = slot * 0.6f;
        float inset = (slot - blockW) / 2f;
        for (int i = 0; i < heights.Length; i++)
        {
            float blockH = contentArea.Height * heights[i];
            float x = contentArea.X + i * slot + inset;
            ctx.FillRoundedRect(x, contentArea.Bottom - blockH, blockW, blockH, Tokens.RadiusSm, blockColor);
        }
    }

    // Donut-only: the sum of the visible slices, drawn in the hole. Follows the
    // total, not hover state, so it stays put while slices pop out on hover.
    private void PaintDonutCenter(IDrawingContext ctx, Rectangle plot)
    {
        if (!ShowCenterTotal || Kind != ChartKind.Donut)
            return;
        var (cx, cy, _, inner) = PieChartRenderer.Geometry(plot, DonutRatio);
        if (inner <= 0.5f)
            return;
        double total = 0;
        foreach (var s in VisibleSlices())
            total += PieChartRenderer.Sanitize(s.Value);
        if (total <= 0)
            return;

        string totalText = FormatCount(total);
        float boxW = inner * 1.7f; // keep the text inside the hole
        float bx = cx - boxW / 2f;
        if (!string.IsNullOrEmpty(CenterCaption))
        {
            ctx.DrawText(
                totalText,
                Tokens.FontFamily,
                Tokens.FontSizeXl,
                1,
                Tokens.Foreground,
                bx,
                cy - 32,
                boxW,
                32,
                hAlign: 1,
                vAlign: 2
            );
            ctx.DrawText(
                CenterCaption,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                0,
                Tokens.ForegroundMuted,
                bx,
                cy + 2,
                boxW,
                18,
                hAlign: 1,
                vAlign: 0
            );
        }
        else
        {
            ctx.DrawText(
                totalText,
                Tokens.FontFamily,
                Tokens.FontSizeXl,
                1,
                Tokens.Foreground,
                bx,
                cy - 18,
                boxW,
                36,
                hAlign: 1,
                vAlign: 1
            );
        }
    }

    private void PaintLegend(IDrawingContext ctx, ChartLayoutEngine.Result layout)
    {
        if (layout.LegendItems.Length == 0)
            return;
        bool pie = IsPieKind(Kind);
        foreach (var item in layout.LegendItems)
        {
            bool hidden = _hidden.Contains(item.Index);
            var color = pie ? ResolveSliceColor(item.Index) : Tokens.ChartColors[item.Index % Tokens.ChartColors.Length];
            if (!pie && item.Index < _series.Count)
                color = _series[item.Index].Color ?? color; // resolved series color by ORIGINAL index
            if (hidden)
                color = Tokens.ForegroundSubtle;
            var r = item.Rect;
            // D-13 states (data.md legend): pressed fills the item's RadiusSm bounds with the
            // press step above the chart's own Surface1 plate; a hovered item's label rises to
            // Foreground (the matching plot-series dim lives in ResolveVisible/VisibleSlices).
            if (item.Index == _pressedLegend)
                ctx.FillRoundedRect(
                    r.X,
                    r.Y,
                    r.Width,
                    r.Height,
                    Tokens.RadiusSm,
                    Tokens.PressStepFor(HostSurface, SurfaceLevel.Surface1)
                );
            ctx.FillRoundedRect(
                r.X,
                r.Y + (r.Height - ChartLayoutEngine.SwatchSize) / 2f,
                ChartLayoutEngine.SwatchSize,
                ChartLayoutEngine.SwatchSize,
                MathF.Min(Tokens.RadiusSm, ChartLayoutEngine.SwatchSize / 2f),
                color
            );
            ctx.DrawText(
                item.Name,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                0,
                hidden ? Tokens.ForegroundSubtle
                    : item.Index == _hoveredLegend ? Tokens.Foreground
                    : Tokens.ForegroundMuted,
                r.X + ChartLayoutEngine.SwatchSize + ChartLayoutEngine.SwatchGap,
                r.Y,
                r.Width,
                r.Height,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_isBusy)
            return; // no crosshair band / tooltip over the skeleton (data.md Busy row)
        if (_hoveredCategory < 0 && _hoveredSlice < 0)
            return;
        var visible = ResolveVisible();
        if (visible.Count == 0)
            return;

        var ticks = ComputeTicks(visible);
        var layout = ComputeLayout(contentArea, ticks);
        var rows = new List<(string Name, string Value, Color Color)>();
        string title;

        if (IsPieKind(Kind))
        {
            // Same filtered slice view as rendering/hit-testing; _hoveredSlice
            // is an original index, so look it up rather than re-indexing.
            var slices = VisibleSlices();
            int hitIdx = slices.FindIndex(s => s.Index == _hoveredSlice);
            if (hitIdx < 0)
                return;
            var hit = slices[hitIdx];
            double total = slices.Sum(s => PieChartRenderer.Sanitize(s.Value));
            rows.Add(
                (hit.Name, $"{FormatValue(hit.Value, ticks.Step)} ({(total > 0 ? hit.Value / total * 100 : 0):0.#}%)", hit.Color)
            );
            title = "";
        }
        else
        {
            if (_hoveredCategory < 0)
                return;
            title = _hoveredCategory < Labels.Length ? Labels[_hoveredCategory] : $"#{_hoveredCategory + 1}";
            foreach (var (s, color, _) in visible)
            {
                if (_hoveredCategory >= s.Values.Length)
                    continue;
                rows.Add((s.Name.Length > 0 ? s.Name : "value", FormatValue(s.Values[_hoveredCategory], ticks.Step), color));
            }
        }
        if (rows.Count == 0)
            return;

        // Measure the box.
        float rowH = Tokens.FontSizeSm + 6;
        float w = 60f;
        foreach (var (name, value, _) in rows)
            w = MathF.Max(
                w,
                8
                    + 6
                    + ThemeRenderer.MeasureText(ctx, name, Tokens.FontSizeSm).Width
                    + 16
                    + ThemeRenderer.MeasureText(ctx, value, Tokens.FontSizeSm).Width
            );
        if (title.Length > 0)
            w = MathF.Max(w, ThemeRenderer.MeasureText(ctx, title, Tokens.FontSizeSm, fontWeight: Tokens.FontWeightBold).Width);
        w += 20;
        float h = (title.Length > 0 ? rowH : 0) + rows.Count * rowH + 12;

        // Anchor: beside the crosshair — right of the hovered column, or below-right
        // of the hovered row when Horizontal — or the plot center for pie.
        float anchorX,
            anchorY;
        if (IsPieKind(Kind))
        {
            anchorX = layout.PlotRect.X + layout.PlotRect.Width / 2f;
            anchorY = layout.PlotRect.Y + layout.PlotRect.Height / 2f;
        }
        else
        {
            int n = Math.Max(Labels.Length, visible.Max(v => v.Series.Values.Length));
            if (Horizontal)
            {
                var (center, _, _) = ChartScale.CategoryBand(
                    _hoveredCategory,
                    Math.Max(n, 1),
                    layout.PlotRect.Y,
                    layout.PlotRect.Height
                );
                anchorX = layout.PlotRect.X + 12;
                anchorY = center;
            }
            else
            {
                var (center, _, _) = ChartScale.CategoryBand(
                    _hoveredCategory,
                    Math.Max(n, 1),
                    layout.PlotRect.X,
                    layout.PlotRect.Width
                );
                anchorX = center;
                anchorY = layout.PlotRect.Y + 12;
            }
        }

        float bx = anchorX + 12;
        if (bx + w > contentArea.X + contentArea.Width)
            bx = anchorX - 12 - w; // flip left near the right edge
        // Max-of-min, not Math.Clamp: a tooltip taller than the content area must
        // degrade to the top edge, not throw (Clamp requires min <= max).
        float by = MathF.Max(contentArea.Y + 4, MathF.Min(anchorY, contentArea.Y + contentArea.Height - h - 4));

        // data.md:208's tooltip row (SurfaceOverlay body, 1px Border, Raise2 shadow) — the same
        // recipe as CodeDisplay's PaintPopupChrome, replicated here since that helper is a private
        // instance method on CodeDisplay with no shared base to hang a common seam off.
        var shadows = Tokens.Raise2.Span;
        for (int i = shadows.Length - 1; i >= 0; i--)
            if (!shadows[i].Inset)
                ctx.DrawBoxShadow(bx, by, w, h, Tokens.RadiusMd, shadows[i]);
        ctx.FillRoundedRectWithBorder(bx, by, w, h, Tokens.RadiusMd, Tokens.SurfaceOverlay, Tokens.Border, 1f);

        float ty = by + 6;
        if (title.Length > 0)
        {
            ctx.DrawText(
                title,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                1,
                Tokens.Foreground,
                bx + 10,
                ty,
                w - 20,
                rowH,
                hAlign: 0,
                vAlign: 1
            );
            ty += rowH;
        }
        foreach (var (name, value, color) in rows)
        {
            ctx.FillRoundedRect(bx + 10, ty + (rowH - 8) / 2, 8, 8, MathF.Min(Tokens.RadiusSm, 8 / 2f), color);
            ctx.DrawText(
                name,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                0,
                Tokens.ForegroundMuted,
                bx + 24,
                ty,
                w - 34,
                rowH,
                hAlign: 0,
                vAlign: 1
            );
            ctx.DrawText(
                value,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                0,
                Tokens.Foreground,
                bx + 10,
                ty,
                w - 20,
                rowH,
                hAlign: 2,
                vAlign: 1
            );
            ty += rowH;
        }
    }
}
