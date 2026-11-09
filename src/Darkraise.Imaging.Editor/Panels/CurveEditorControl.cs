using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Imaging.Editor.Panels;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// Custom-painted plot for a tone curve (FR-UI-06 v0.7b): a person drags control points against the
/// identity diagonal to reshape <see cref="CurvesEditorState.Active"/>. This control owns no curve
/// maths — point ordering, the 16-point cap and identity detection all stay in <see cref="CurveModel"/>;
/// it only maps pixels to and from the 0..1 plot space, paints, and routes gestures.
///
/// <para>Raises the same four-signal shape <c>Slider</c> now does (<see cref="EditStarted"/>,
/// <see cref="Edited"/>, <see cref="EditFinished"/>, <see cref="EditCancelled"/>), so the Properties
/// panel drives a curve drag through exactly the scrub lifecycle it drives a slider drag through: one
/// drag is one history entry, and Escape rolls it back instead of committing it.</para>
/// </summary>
internal sealed class CurveEditorControl : Control
{
    private const int VkEscape = 0x1B;

    // Generous enough to grab a point without pixel-perfect aim (roughly a slider thumb's own radius),
    // small enough that two points a few pixels apart can still be told apart.
    private const int HitRadiusPixels = 8;

    private const float PointRadius = 4f;
    private const float DraggedPointRadius = 6f;
    private const float SelectionRingGap = 2f;
    private const float SelectionRingThickness = 1.5f;

    // The plot's corners are where the end points live, so the plot stands this far in from every edge
    // the control does not otherwise pad: a held, selected end point's ring would be cut at the edge.
    internal static readonly int PointReach = (int)
        MathF.Ceiling(DraggedPointRadius + SelectionRingGap + (SelectionRingThickness / 2));

    public CurveEditorControl()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
    }

    private CurvesEditorState? _model;

    // Non-null exactly while a drag is live. This — not IsPressed/HasMouseCapture, which a direct
    // OnMouseDown/OnMouseMove call (as every test here makes) never sets — is what OnMouseMove and
    // OnKeyDown gate on, mirroring Slider's own _preDragValue.
    private CurvePointId? _draggedPointId;

    // Null when the dragged point was ADDED by this gesture (Escape must remove it entirely); holds
    // the point's position at drag-start when an EXISTING point was grabbed (Escape restores this).
    private PointD? _preDragPosition;

    /// <summary>
    /// The engine-computed tonal histogram to paint behind the grid (task 11). Pushed in by
    /// <c>PropertiesPanelView</c> whenever <c>PropertiesPanelViewModel.Histogram</c> changes — this
    /// control never requests one itself, so a repaint here never opens an engine round trip.
    /// </summary>
    public HistogramData? Histogram
    {
        get => _histogram;
        set
        {
            if (ReferenceEquals(_histogram, value))
                return;
            _histogram = value;
            Invalidate();
        }
    }

    private HistogramData? _histogram;

    /// <summary>Selects the dimmer bar tone while <see cref="Histogram"/> is a preview-quality pass.</summary>
    public bool HistogramIsPreviewQuality
    {
        get => _histogramIsPreviewQuality;
        set
        {
            if (_histogramIsPreviewQuality == value)
                return;
            _histogramIsPreviewQuality = value;
            Invalidate();
        }
    }

    private bool _histogramIsPreviewQuality;

    private bool _fillWidth;

    /// <summary>Measures as a square as wide as the space offered, so the plot fills its panel (spec §6.4).</summary>
    public bool FillWidth
    {
        get => _fillWidth;
        set
        {
            if (_fillWidth == value)
                return;
            _fillWidth = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    private bool _axisBars;

    /// <summary>Gradient bars along both axes: output up the left edge, input along the bottom (spec §6.4).</summary>
    public bool AxisBars
    {
        get => _axisBars;
        set
        {
            if (_axisBars == value)
                return;
            _axisBars = value;
            Invalidate();
        }
    }

    private CurvePointId? _selectedPoint;

    /// <summary>
    /// The point the last press grabbed or added, which the Properties panel's Input and Output fields read and move;
    /// null when none is selected or it was removed.
    /// </summary>
    public CurvePointId? SelectedPoint
    {
        get => _selectedPoint;
        set
        {
            if (_selectedPoint == value)
                return;
            _selectedPoint = value;
            Invalidate();
            SelectionChanged?.Invoke();
        }
    }

    public event Action? SelectionChanged;

    public override Size MeasureOverride(Size available)
    {
        if (!_fillWidth || available.Width <= 0 || available.Width == int.MaxValue)
            return base.MeasureOverride(available);
        return new Size(available.Width, available.Width);
    }

    /// <summary>
    /// The four channels this plot edits, and which one <see cref="CurvesEditorState.ActiveChannel"/>
    /// currently routes gestures to. Switching channels is entirely this state's own concern (e.g. a
    /// future channel-tab strip) — this control simply reads <see cref="CurvesEditorState.Active"/> at
    /// paint and gesture time, so it never needs telling separately.
    /// </summary>
    public CurvesEditorState? Model
    {
        get => _model;
        set
        {
            if (ReferenceEquals(_model, value))
                return;
            Unsubscribe();
            _model = value;
            Subscribe();
            // A drag against the OLD model makes no sense once the model itself has been swapped out
            // from under it (a fresh Rebuild(), never a mid-drag reassignment in practice) — dropped
            // silently rather than trying to roll it back into a model that no longer applies.
            _draggedPointId = null;
            _preDragPosition = null;
            SelectedPoint = null;
            Invalidate();
        }
    }

    /// <summary>
    /// Deliberately the same four-signal shape as Slider's (ValueChanged/DragCompleted/DragCancelled,
    /// plus an explicit start): the Properties panel drives a curve drag through exactly the scrub
    /// lifecycle it drives a slider drag through, so a curve edit is also one history entry and an
    /// abandoned curve drag also rolls back.
    /// </summary>
    public event Action? EditStarted;
    public event Action? Edited;
    public event Action? EditFinished;
    public event Action? EditCancelled;

    private void Subscribe()
    {
        if (_model is not { } model)
            return;
        model.Composite.Changed += OnModelChanged;
        model.Red.Changed += OnModelChanged;
        model.Green.Changed += OnModelChanged;
        model.Blue.Changed += OnModelChanged;
    }

    private void Unsubscribe()
    {
        if (_model is not { } model)
            return;
        model.Composite.Changed -= OnModelChanged;
        model.Red.Changed -= OnModelChanged;
        model.Green.Changed -= OnModelChanged;
        model.Blue.Changed -= OnModelChanged;
    }

    /// <summary>
    /// Repaint only. <see cref="CurveModel.Changed"/> also fires for a write that ISN'T a person's
    /// gesture — e.g. <see cref="CurvesEditorState.LoadFrom"/> reloading this control's own model when
    /// a panel reselects a different Curves layer. Relaying that as <see cref="Edited"/> would open an
    /// interactive session nobody asked for and nothing would ever close — the exact session-leak
    /// PropertiesPanelView's own RefreshValues remarks describe for sliders, reopened here instead.
    /// <see cref="Edited"/> is raised ONLY from this control's own mouse/keyboard handlers below, never
    /// from this subscription.
    /// </summary>
    private void OnModelChanged() => Invalidate();

    protected override void OnDisposing()
    {
        Unsubscribe();
        base.OnDisposing();
    }

    // ── Pixel <-> plot mapping ──
    //
    // Both directions divide by Width-1/Height-1 — the control's own bounds, matching what
    // OnMouseDown's local x/y are measured against — not contentArea's, mirroring ColorSquareControl's
    // ValueAt. Y is inverted: plot (0,0) is the bottom-left (black in, black out), pixel (0,0) is the
    // top-left.

    internal PointD ToPlot(int x, int y)
    {
        var plot = PlotRect(new Rectangle(0, 0, Width, Height));
        double w = Math.Max(1, plot.Width - 1);
        double h = Math.Max(1, plot.Height - 1);
        double px = Math.Clamp((x - plot.X) / w, 0.0, 1.0);
        double py = Math.Clamp(1.0 - ((y - plot.Y) / h), 0.0, 1.0);
        return new PointD(px, py);
    }

    internal (int X, int Y) ToPixel(PointD plot)
    {
        var area = PlotRect(new Rectangle(0, 0, Width, Height));
        double w = Math.Max(1, area.Width - 1);
        double h = Math.Max(1, area.Height - 1);
        int x = area.X + (int)Math.Round(plot.X * w);
        int y = area.Y + (int)Math.Round((1.0 - plot.Y) * h);
        return (x, y);
    }

    /// <summary>
    /// Where the plot sits inside <paramref name="area"/>: inset by <see cref="PointReach"/> on every side, or, with
    /// <see cref="AxisBars"/>, what is left right of the output bar and above the input bar, still inset at the top
    /// and the right.
    /// </summary>
    private Rectangle PlotRect(Rectangle area)
    {
        int band = _axisBars ? Math.Max(PointReach, EditorMetrics.CurveAxisBar + Tokens.SpacingXs) : PointReach;
        return new Rectangle(
            area.X + band,
            area.Y + PointReach,
            Math.Max(1, area.Width - band - PointReach),
            Math.Max(1, area.Height - band - PointReach)
        );
    }

    private CurvePointId? FindNearestPoint(int x, int y)
    {
        if (_model is not { } model)
            return null;
        CurvePointId? best = null;
        double bestDistanceSq = double.MaxValue;
        foreach (var (id, position) in model.Active.Points)
        {
            var (px, py) = ToPixel(position);
            double dx = px - x;
            double dy = py - y;
            double distanceSq = dx * dx + dy * dy;
            if (distanceSq <= (double)HitRadiusPixels * HitRadiusPixels && distanceSq < bestDistanceSq)
            {
                best = id;
                bestDistanceSq = distanceSq;
            }
        }
        return best;
    }

    // ── Gestures ──

    protected override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (_model is not { } model || !Enabled)
            return;

        if (button == MouseButton.Right)
        {
            // A whole gesture in one shot — like a checkbox click, not a drag: it scrubs and commits
            // together, so a right-click delete is also exactly one history entry.
            if (FindNearestPoint(x, y) is { } removedId && model.Active.RemovePoint(removedId))
            {
                if (SelectedPoint == removedId)
                    SelectedPoint = null;
                Edited?.Invoke();
                EditFinished?.Invoke();
            }
            return;
        }

        if (button != MouseButton.Left)
            return;

        var existing = FindNearestPoint(x, y);
        if (existing is { } existingId)
        {
            var position = model.Active.Points.First(p => p.Id == existingId).Position;
            _draggedPointId = existingId;
            _preDragPosition = position;
            SelectedPoint = existingId;
            CaptureMouse();
            EditStarted?.Invoke();
            return;
        }

        // Empty plot: adding is itself the drag's first edit step (an AddPoint that fails — the
        // 16-point cap, or an X collision — leaves nothing to drag, so no event and no capture, the
        // same way a rejected move later leaves the drag exactly where it was).
        var added = model.Active.AddPoint(ToPlot(x, y));
        if (added is not { } addedId)
            return;

        _draggedPointId = addedId;
        _preDragPosition = null;
        SelectedPoint = addedId;
        CaptureMouse();
        EditStarted?.Invoke();
        Edited?.Invoke();
    }

    protected override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_model is not { } model || _draggedPointId is not { } id)
            return;
        // A rejected move (unknown id, or no room left between neighbours) leaves the point exactly
        // where it was and keeps the drag alive rather than ending it — MovePoint already clamps every
        // ordinary in-range drag and returns true, so committing (or cancelling) a half-finished edit
        // here on the rare rejection would be the wrong call.
        if (model.Active.MovePoint(id, ToPlot(x, y)))
            Edited?.Invoke();
    }

    protected override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left || _draggedPointId is null)
            return;
        _draggedPointId = null;
        _preDragPosition = null;
        if (HasMouseCapture)
            ReleaseMouseCapture();
        EditFinished?.Invoke();
    }

    protected override bool OnKeyDown(int keyCode)
    {
        if (keyCode == VkEscape && _draggedPointId is { } id && _model is { } model)
        {
            // Roll back rather than commit: restore the pre-drag position for a point that already
            // existed, or remove one this very gesture added — either way the model ends up exactly as
            // it stood before the drag began, matching Slider's own Escape contract.
            if (_preDragPosition is { } previous)
                model.Active.MovePoint(id, previous);
            else
            {
                model.Active.RemovePoint(id);
                if (SelectedPoint == id)
                    SelectedPoint = null;
            }

            _draggedPointId = null;
            _preDragPosition = null;
            if (HasMouseCapture)
                ReleaseMouseCapture();
            EditCancelled?.Invoke();
            return true;
        }
        return base.OnKeyDown(keyCode);
    }

    // ── Test seams ──
    // Darkfoto.App.Tests has no access to Control's protected internal OnMouseDown/OnMouseMove/
    // OnMouseUp/OnKeyDown (they're declared in Darkraise.Win32UI, a different assembly, which grants no
    // InternalsVisibleTo to this repo's test project) — these forward to them exactly as
    // ColorSquareControl.PickForTest and Slider's internal OnKeyDown(keyCode, shift) overload do.

    internal void MouseDownForTest(MouseButton button, int x, int y) => OnMouseDown(button, x, y);

    internal void MouseMoveForTest(int x, int y) => OnMouseMove(x, y);

    internal void MouseUpForTest(MouseButton button, int x, int y) => OnMouseUp(button, x, y);

    internal bool KeyDownForTest(int keyCode) => OnKeyDown(keyCode);

    /// <summary>
    /// Starts a drag on <paramref name="id"/> directly, bypassing pixel hit-testing. Exists for the one
    /// scenario a click genuinely cannot reach: two points close enough together to trigger
    /// CurveModel's own no-room-between-neighbours rejection sit well under a pixel apart at any control
    /// size a person could plausibly use, so no click could ever land on one over the other on purpose.
    /// </summary>
    internal void BeginDragForTest(CurvePointId id)
    {
        if (_model is not { } model)
            return;
        foreach (var (pointId, position) in model.Active.Points)
        {
            if (pointId != id)
                continue;
            _draggedPointId = id;
            _preDragPosition = position;
            CaptureMouse();
            EditStarted?.Invoke();
            return;
        }
    }

    private Func<double, double>? _underlay;

    /// <summary>A curve drawn behind the point curve, such as Develop's parametric curve; null draws none.</summary>
    public Func<double, double>? Underlay
    {
        get => _underlay;
        set
        {
            _underlay = value;
            Invalidate();
        }
    }

    // ── Painting ──
    // Back to front: background, grid, histogram, identity diagonal, the spline through the current
    // points, then the points themselves with the dragged one emphasized. The histogram paints between
    // the grid and the diagonal, behind everything interactive.

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var plot = PlotRect(contentArea);
        if (_axisBars)
            PaintAxisBars(ctx, contentArea, plot);
        ctx.FillRectangle(plot.X, plot.Y, plot.Width, plot.Height, Tokens.SurfaceSunken);

        PaintGrid(ctx, plot);
        HistogramPainter.Paint(ctx, plot, Histogram, HistogramIsPreviewQuality);
        PaintIdentityDiagonal(ctx, plot);
        PaintUnderlay(ctx, plot);

        if (_model is not { } model)
            return;

        var points = model.Active.Points;
        PaintSpline(ctx, plot, points);
        PaintPoints(ctx, contentArea, points);
    }

    internal void PaintForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    private void PaintUnderlay(IDrawingContext ctx, Rectangle area)
    {
        if (_underlay is not { } curve || area.Width < 2)
            return;
        using var path = ctx.CreatePath();
        for (int i = 0; i <= area.Width; i++)
        {
            double y = Math.Clamp(curve(i / (double)area.Width), 0, 1);
            float px = area.X + i;
            float py = area.Y + (float)((1 - y) * area.Height);
            if (i == 0)
                path.MoveTo(px, py);
            else
                path.LineTo(px, py);
        }
        ctx.StrokePath(path, Tokens.ForegroundMuted, thickness: 1.5f);
    }

    /// <summary>Output up the left edge, input along the bottom, each from black to the active channel's colour.</summary>
    private void PaintAxisBars(IDrawingContext ctx, Rectangle area, Rectangle plot)
    {
        int bar = EditorMetrics.CurveAxisBar;
        var black = new Color(0, 0, 0);
        var bright = ChannelColor();
        ctx.FillRoundedRectGradient(
            area.X,
            plot.Y,
            bar,
            plot.Height,
            new CornerRadius(0),
            LinearGradient.Vertical(bright, black)
        );
        GradientStop[] stops = [new GradientStop(0f, black), new GradientStop(1f, bright)];
        ctx.FillRoundedRectGradient(
            plot.X,
            area.Bottom - bar,
            plot.Width,
            bar,
            new CornerRadius(0),
            new LinearGradient((0f, 0.5f), (1f, 0.5f), stops)
        );
    }

    private Color ChannelColor() => CurveChannelColors.For(_model?.ActiveChannel ?? CurveChannel.Composite);

    private static void PaintGrid(IDrawingContext ctx, Rectangle area)
    {
        for (int i = 1; i < 4; i++)
        {
            float fx = area.X + area.Width * i / 4f;
            float fy = area.Y + area.Height * i / 4f;
            ctx.DrawLine(fx, area.Y, fx, area.Bottom, Tokens.BorderSubtle);
            ctx.DrawLine(area.X, fy, area.Right, fy, Tokens.BorderSubtle);
        }
    }

    private static void PaintIdentityDiagonal(IDrawingContext ctx, Rectangle area) =>
        ctx.DrawLine(area.X, area.Bottom, area.Right, area.Y, Tokens.Border);

    private void PaintSpline(IDrawingContext ctx, Rectangle area, IReadOnlyList<(CurvePointId Id, PointD Position)> points)
    {
        if (points.Count < 2 || area.Width < 2)
            return;
        var lut = CubicSpline.BuildLut([.. points.Select(p => p.Position)], area.Width);
        using var path = ctx.CreatePath();
        path.MoveTo(area.X, area.Y + (1f - lut[0]) * area.Height);
        for (int i = 1; i < lut.Length; i++)
            path.LineTo(area.X + i, area.Y + (1f - lut[i]) * area.Height);
        ctx.StrokePath(path, CurveChannelColors.Ink(_model?.ActiveChannel ?? CurveChannel.Composite, Tokens), thickness: 2f);
    }

    private void PaintPoints(IDrawingContext ctx, Rectangle area, IReadOnlyList<(CurvePointId Id, PointD Position)> points)
    {
        foreach (var (id, position) in points)
        {
            var (px, py) = ToPixel(position);
            float r = id == _draggedPointId ? DraggedPointRadius : PointRadius;
            float x = area.X + px - r;
            float y = area.Y + py - r;
            ctx.FillEllipse(x, y, r * 2, r * 2, Tokens.Primary.Base);
            ctx.DrawEllipse(x, y, r * 2, r * 2, Tokens.Border, thickness: 1f);
            if (id == _selectedPoint)
                ctx.DrawEllipse(
                    x - SelectionRingGap,
                    y - SelectionRingGap,
                    (r + SelectionRingGap) * 2,
                    (r + SelectionRingGap) * 2,
                    Tokens.Foreground,
                    thickness: SelectionRingThickness
                );
        }
    }
}
