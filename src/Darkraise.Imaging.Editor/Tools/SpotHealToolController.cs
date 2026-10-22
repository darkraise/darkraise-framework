using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// FR-TOOL-08's spot heal (doc 05 §Stroke tools): a click or drag marks the spot, and release queues the
/// heal. Nothing touches the picture during the drag; the marked area is drawn over the canvas instead,
/// and stays drawn until its heal lands or fails, so a quick run of dabs shows what is still to come.
/// Switching tool or document clears the marks; the heals themselves still run.
/// </summary>
public sealed class SpotHealToolController(ToolId id, SpotHealOptionsViewModel options, Action<string>? report = null)
    : IToolController
{
    internal const string NoLayer = "Select a layer to heal.";

    /// <summary>Points closer than this to the last one, in document pixels, add nothing to the path.</summary>
    private const double MinStepPx = 1.0;

    /// <summary>The marked area is drawn opaque inside one opacity layer, so overlapping dabs do not darken.</summary>
    private const float OverlayOpacity = 0.45f;

    private static readonly Color OverlayInk = new(230, 60, 60);

    private sealed class Stroke(PointD first, double healRadius)
    {
        public List<PointD> Path { get; } = [first];
        public double HealRadius { get; } = healRadius;
    }

    private ToolContext? _context;
    private Stroke? _live;
    private readonly List<Stroke> _pending = [];

    public ToolId Id => id;

    public CursorType SystemCursor => CursorType.Cross;

    public CustomCursor? Cursor => null;

    public ToolOptionsViewModel? Options => options;

    public bool PaintsOverlay => true;

    public bool IsTipClamped(CanvasViewState view, double dpiScale) =>
        HealRadius() * view.Scale / dpiScale < BrushToolController.MinOutlineRadiusPx;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        IsTipClamped(view, dpiScale) ? ToolCursors.HealTip : ToolCursors.Cross;

    public PointD? HoverPoint { get; private set; }

    /// <summary>Heals submitted and not yet landed or failed; each is still drawn.</summary>
    internal int PendingCount => _pending.Count;

    internal bool IsStroking => _live is not null;

    public void Activate(ToolContext context) => _context = context;

    public void Deactivate()
    {
        _live = null;
        // The heals themselves run on; only their marks go, since the document they mark may be about
        // to leave the canvas.
        _pending.Clear();
        HoverPoint = null;
        _context = null;
    }

    public void PointerLeave() => HoverPoint = null;

    public void PointerDown(in CanvasPointerEvent e)
    {
        HoverPoint = e.Document;
        if (e.Button != PointerButton.Left || _context is null || _live is not null)
            return;
        if (_context.GetTargetLayer() is null)
        {
            report?.Invoke(NoLayer);
            return;
        }
        _live = new Stroke(e.Document, HealRadius());
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        HoverPoint = e.Document;
        if (_live is { } stroke)
            Extend(stroke, e.Document);
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        HoverPoint = e.Document;
        if (_live is not { } stroke)
            return;
        Extend(stroke, e.Document);
        _live = null;
        Submit(stroke);
    }

    public string HintFor(KeyModifiers modifiers) => ToolHints.For(Id, modifiers);

    public bool HandleKey(in KeyChord chord)
    {
        if (chord is { KeyCode: 0x1B, Ctrl: false, Shift: false, Alt: false } && _live is not null)
        {
            _live = null;
            _context?.Invalidate?.Invoke();
            return true;
        }
        return false;
    }

    /// <summary>
    /// The cursor ring in DIPs, at the HEAL radius rather than the brush's, so the ring shows what a
    /// click will take. Same unit conversion as <c>BrushToolController.OutlineFor</c>.
    /// </summary>
    public (PointD Center, double RadiusPx)? OutlineFor(CanvasViewState view, double dpiScale)
    {
        if (HoverPoint is not { } point)
            return null;
        var physical = view.DocumentToScreen(point);
        var center = new PointD(physical.X / dpiScale, physical.Y / dpiScale);
        var radius = Math.Max(HealRadius() * view.Scale / dpiScale, BrushToolController.MinOutlineRadiusPx);
        return (center, radius);
    }

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale)
    {
        ArgumentNullException.ThrowIfNull(dc);
        if (_pending.Count > 0 || _live is not null)
        {
            dc.PushOpacity(OverlayOpacity);
            foreach (var stroke in _pending)
                Mark(dc, view, dpiScale, stroke);
            if (_live is { } live)
                Mark(dc, view, dpiScale, live);
            dc.PopOpacity();
        }
        if (!IsTipClamped(view, dpiScale) && OutlineFor(view, dpiScale) is { } outline)
            dc.DrawEllipse(
                (float)(outline.Center.X - outline.RadiusPx),
                (float)(outline.Center.Y - outline.RadiusPx),
                (float)(outline.RadiusPx * 2),
                (float)(outline.RadiusPx * 2),
                new Color(255, 255, 255),
                1f
            );
    }

    private double HealRadius() => SpotHeal.HealRadius(options.Size / 2.0, (float)options.Hardness);

    private static void Extend(Stroke stroke, PointD point)
    {
        var last = stroke.Path[^1];
        double dx = point.X - last.X,
            dy = point.Y - last.Y;
        if (dx * dx + dy * dy >= MinStepPx * MinStepPx)
            stroke.Path.Add(point);
    }

    private void Submit(Stroke stroke)
    {
        if (_context?.HealSpot is not { } heal || _context.GetTargetLayer() is not { } target)
            return;
        var request = new SpotHealRequest(
            target,
            [.. stroke.Path],
            options.Size / 2.0,
            (float)options.Hardness,
            options.SampleAllLayers
        );
        _pending.Add(stroke);
        _ = AwaitAsync(heal(request), stroke);
    }

    private async Task AwaitAsync(Task<bool> heal, Stroke stroke)
    {
        try
        {
            await heal;
        }
        catch (Exception)
        {
            // The runner reports what went wrong; here only the mark has to go.
        }
        finally
        {
            _pending.Remove(stroke);
            _context?.Invalidate?.Invoke();
        }
    }

    // A capsule along the path at the heal radius: a disc at every point and a band between them, all
    // in one ink so the opacity layer above shows their union evenly.
    private static void Mark(IDrawingContext dc, CanvasViewState view, double dpiScale, Stroke stroke)
    {
        float r = (float)(stroke.HealRadius * view.Scale / dpiScale);
        PointD? previous = null;
        foreach (var point in stroke.Path)
        {
            var physical = view.DocumentToScreen(point);
            float x = (float)(physical.X / dpiScale),
                y = (float)(physical.Y / dpiScale);
            dc.FillEllipse(x - r, y - r, 2 * r, 2 * r, OverlayInk);
            if (previous is { } p)
                dc.DrawLine((float)p.X, (float)p.Y, x, y, OverlayInk, 2 * r);
            previous = new PointD(x, y);
        }
    }
}
