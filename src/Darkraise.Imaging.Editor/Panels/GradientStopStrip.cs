using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Imaging.Editor.Panels;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// The gradient stop editor's direct-manipulation strip (FR-TOOL-06): the ramp with its colour stops
/// below and its alpha stops above, each draggable.
///
/// <para>Modelled on <see cref="CurveEditorControl"/>, which solves the same problem — control points
/// dragged along an axis, hit-tested by proximity, added by clicking empty track and deleted by a
/// double-click. All of the rules live in <see cref="GradientStopModel"/>; this paints it and turns
/// pixels into positions, so nothing about validity can be got wrong by dragging.</para>
/// </summary>
internal sealed class GradientStopStrip : Control
{
    /// <summary>Height of the ramp band. The two handle rails sit above and below it.</summary>
    private const int RampHeight = 40;

    private const int HandleHalfWidth = 5;
    private const int RailHeight = 14;

    /// <summary>How near a handle a press must land to grab it, in DIPs.</summary>
    private const double GrabRadius = 8.0;

    private static readonly Color Ink = new(0xC8, 0xC8, 0xC8);
    private static readonly Color Outline = new(0x20, 0x20, 0x20);
    private static readonly Color Selected = new(0x00, 0xBC, 0xE6);

    /// <summary>The checkerboard the alpha track reads against, matching the canvas's own greys.</summary>
    private static readonly Color CheckLight = new(0x60, 0x60, 0x60);

    private static readonly Color CheckDark = new(0x4C, 0x4C, 0x4C);

    private GradientStopModel _model = new(
        new ColorRgba(0, 0, 0, 255),
        new ColorRgba(255, 255, 255, 255)
    );
    private GradientStopId? _dragging;
    private bool _draggingAlpha;

    public GradientStopStrip() => Height = RampHeight + (RailHeight * 2) + 8;

    public GradientStopModel Model
    {
        get => _model;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _model = value;
            Selection = null;
            Invalidate();
        }
    }

    /// <summary>The stop the properties fields below the strip are editing, or null for none.</summary>
    public GradientStopId? Selection { get; private set; }

    /// <summary>True when <see cref="Selection"/> names an ALPHA stop rather than a colour stop.</summary>
    public bool SelectionIsAlpha { get; private set; }

    public event Action? SelectionChanged;

    // ── Input ───────────────────────────────────────────────────────────
    // The framework declares these protected internal, which an override may only narrow to protected
    // across an assembly boundary (CS0507) — so each forwards to an internal twin a test can drive,
    // exactly as CanvasControl and RulerControl do.

    protected override void OnMouseDown(MouseButton button, int x, int y) =>
        HandleMouseDown(button, x, y);

    protected override void OnMouseMove(int x, int y) => HandleMouseMove(x, y);

    protected override void OnMouseUp(MouseButton button, int x, int y) =>
        HandleMouseUp(button, x, y);

    protected override void OnMouseDoubleClick(MouseButton button, int x, int y) =>
        HandleDoubleClick(button, x, y);

    internal void HandleMouseDown(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left)
            return;
        bool alpha = y < RailHeight;
        if (Hit(x, alpha) is { } id)
        {
            Select(id, alpha);
            _dragging = id;
            _draggingAlpha = alpha;
            CaptureMouse();
            return;
        }

        // Empty track: add a stop there. Its value is sampled from the ramp so the new stop starts
        // where the gradient already was, which is what makes adding one feel like a refinement rather
        // than a jump.
        double position = PositionAt(x);
        if (alpha)
        {
            if (_model.Alphas.Add(position, SampleAlpha(position)) is { } added)
                Select(added, alpha: true);
        }
        else if (y > RailHeight + RampHeight)
        {
            if (_model.Colors.Add(position, SampleColor(position)) is { } added)
                Select(added, alpha: false);
        }
        Invalidate();
    }

    internal void HandleMouseMove(int x, int y)
    {
        if (_dragging is not { } id)
            return;
        double position = PositionAt(x);
        if (_draggingAlpha)
            _model.Alphas.Move(id, position);
        else
            _model.Colors.Move(id, position);
        Invalidate();
    }

    internal void HandleMouseUp(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left || _dragging is null)
            return;
        _dragging = null;
        if (HasMouseCapture)
            ReleaseMouseCapture();
    }

    /// <summary>Double-click removes a stop, which the model refuses at the two-stop floor.</summary>
    internal void HandleDoubleClick(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left)
            return;
        bool alpha = y < RailHeight;
        if (Hit(x, alpha) is not { } id)
            return;
        bool removed = alpha ? _model.Alphas.Remove(id) : _model.Colors.Remove(id);
        if (removed)
            Select(null, alpha);
        Invalidate();
    }

    private void Select(GradientStopId? id, bool alpha)
    {
        Selection = id;
        SelectionIsAlpha = alpha;
        SelectionChanged?.Invoke();
    }

    private GradientStopId? Hit(int x, bool alpha)
    {
        double best = GrabRadius;
        GradientStopId? found = null;
        if (alpha)
        {
            foreach (var stop in _model.Alphas.Stops)
            {
                double distance = Math.Abs(XOf(stop.Position) - x);
                if (distance <= best)
                {
                    best = distance;
                    found = stop.Id;
                }
            }
        }
        else
        {
            foreach (var stop in _model.Colors.Stops)
            {
                double distance = Math.Abs(XOf(stop.Position) - x);
                if (distance <= best)
                {
                    best = distance;
                    found = stop.Id;
                }
            }
        }
        return found;
    }

    private double TrackWidth => Math.Max(1, Width - (HandleHalfWidth * 2));

    private double XOf(double position) => HandleHalfWidth + (position * TrackWidth);

    private double PositionAt(int x) => Math.Clamp((x - HandleHalfWidth) / TrackWidth, 0.0, 1.0);

    private ColorRgba SampleColor(double position) =>
        GradientPreview.SampleAt(_model.BuildSpec(), position);

    private double SampleAlpha(double position) =>
        GradientPreview.SampleAt(_model.BuildSpec(), position).A / 255.0;

    // ── Paint ───────────────────────────────────────────────────────────

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        float rampTop = contentArea.Y + RailHeight;
        // Built once per paint rather than per column: BuildSpec allocates two arrays.
        var spec = _model.BuildSpec();

        // One column per pixel through the real sampler, over a checkerboard so the alpha track is
        // visible as transparency rather than as a colour change.
        for (int i = 0; i < contentArea.Width; i++)
        {
            float x = contentArea.X + i;
            double position = Math.Clamp((i - HandleHalfWidth) / TrackWidth, 0.0, 1.0);
            var sample = GradientPreview.SampleAt(spec, position);
            for (int band = 0; band < RampHeight; band += 8)
            {
                var under = ((i / 8) + (band / 8)) % 2 == 0 ? CheckLight : CheckDark;
                ctx.FillRectangle(x, rampTop + band, 1, Math.Min(8, RampHeight - band), under);
            }
            ctx.FillRectangle(
                x,
                rampTop,
                1,
                RampHeight,
                new Color(sample.R, sample.G, sample.B, sample.A)
            );
        }

        foreach (var stop in _model.Alphas.Stops)
            PaintHandle(
                ctx,
                (float)(contentArea.X + XOf(stop.Position)),
                contentArea.Y + RailHeight,
                up: false,
                Grey(stop.Value),
                stop.Id == Selection && SelectionIsAlpha
            );

        foreach (var stop in _model.Colors.Stops)
            PaintHandle(
                ctx,
                (float)(contentArea.X + XOf(stop.Position)),
                rampTop + RampHeight,
                up: true,
                new Color(stop.Value.R, stop.Value.G, stop.Value.B),
                stop.Id == Selection && !SelectionIsAlpha
            );
    }

    private static Color Grey(double alpha)
    {
        byte level = (byte)Math.Clamp(alpha * 255.0, 0, 255);
        return new Color(level, level, level);
    }

    /// <summary>
    /// A filled square with a border, the border taking the selection colour. Squares rather than the
    /// house-shaped markers Photoshop uses: the drawing context has no polygon primitive, and a shape
    /// that has to be faked out of rectangles reads worse than an honest square.
    /// </summary>
    private static void PaintHandle(
        IDrawingContext ctx,
        float centreX,
        float baseY,
        bool up,
        Color fill,
        bool selected
    )
    {
        float top = up ? baseY : baseY - RailHeight;
        float size = HandleHalfWidth * 2;
        ctx.FillRectangle(centreX - HandleHalfWidth, top, size, RailHeight, fill);
        var border = selected ? Selected : Outline;
        ctx.DrawRectangle(centreX - HandleHalfWidth, top, size, RailHeight, border);
        if (selected)
            ctx.DrawRectangle(
                centreX - HandleHalfWidth - 1,
                top - 1,
                size + 2,
                RailHeight + 2,
                Ink
            );
    }
}
