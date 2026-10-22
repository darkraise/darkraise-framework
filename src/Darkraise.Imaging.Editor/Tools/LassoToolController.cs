using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// Freehand and polygonal lasso (FR-SEL-02). One class constructed twice: both accumulate a point list
/// and commit one polygon, and differ only in what adds a point — pointer movement, or a click.
/// </summary>
public sealed class LassoToolController(ToolId id, bool polygonal, SelectionModeState modes, Action<string>? report = null)
    : IToolController
{
    /// <summary>
    /// A click within this many DOCUMENT pixels of the first point closes a polygon, which is how a
    /// person finishes one without hunting for the exact starting pixel.
    /// </summary>
    private const double CloseRadiusDoc = 6.0;

    /// <summary>Freehand points closer together than this are dropped: a drag emits far more samples than a mask needs.</summary>
    private const double MinFreehandStepDoc = 1.0;

    private readonly List<PointD> _points = [];
    private ToolContext? _context;
    private bool _dragging;

    public ToolId Id => id;
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => CursorType.Cross;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        ToolCursors.ForSelection(
            polygonal ? ToolCursors.PolygonLasso : ToolCursors.Lasso,
            _points.Count > 0 ? modes.Latched : SelectionModeState.Resolve(modes.Mode, modifiers)
        );

    public ToolOptionsViewModel? Options => null;

    /// <inheritdoc cref="MarqueeToolController.LastOperation"/>
    public Task LastOperation { get; private set; } = Task.CompletedTask;

    public bool PaintsOverlay => _points.Count > 0;

    public void Activate(ToolContext context) => _context = context;

    public void Deactivate()
    {
        Abandon();
        _context = null;
    }

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _context is null)
            return;

        if (!polygonal)
        {
            _points.Clear();
            _points.Add(e.Document);
            _dragging = true;
            modes.Latch(e.Modifiers);
            return;
        }

        // A polygon's first click latches the mode; later clicks must not, or holding Shift only on the
        // last click would silently change what the whole gesture does.
        if (_points.Count == 0)
            modes.Latch(e.Modifiers);

        // The double-click pass fires IN ADDITION to the ordinary down (CanvasPointerEvent's own
        // remarks), so a closing double-click arrives here as a second event on a point already added.
        if (e.ClickCount >= 2 || IsNearFirstPoint(e.Document))
        {
            Commit();
            return;
        }
        _points.Add(e.Document);
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        if (polygonal)
        {
            // The rubber band to the pointer is drawn from this, without committing a vertex.
            if (_points.Count > 0)
                _preview = e.Document;
            return;
        }

        if (!_dragging)
            return;
        if (_points.Count > 0 && Distance(_points[^1], e.Document) < MinFreehandStepDoc)
            return;
        _points.Add(e.Document);
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        if (polygonal || e.Button != PointerButton.Left || !_dragging)
            return;
        _dragging = false;
        _points.Add(e.Document);
        Commit();
    }

    public string HintFor(KeyModifiers modifiers) =>
        ToolHints.Selection(polygonal ? "Click points" : "Drag", modes.Mode, modifiers);

    public bool HandleKey(in KeyChord chord)
    {
        // FR-SEL-02: "ESC cancels an in-progress lasso". Reachable only because CanvasControl.OnKeyDown
        // now calls HandleKey at all — through v0.5 nothing did.
        if (chord is { KeyCode: 0x1B, Ctrl: false, Shift: false, Alt: false } && _points.Count > 0)
        {
            Abandon();
            return true;
        }
        // Enter closes an in-progress polygon, the way Photoshop does, for a person who would rather not
        // aim at the first point.
        if (chord is { KeyCode: 0x0D } && polygonal && _points.Count >= 3)
        {
            Commit();
            return true;
        }
        return false;
    }

    private PointD? _preview;

    /// <summary>
    /// The gesture's points projected into DIPs, plus the rubber-band point a polygon trails to the
    /// pointer. Separated from <see cref="PaintOverlay"/> so the projection can be asserted without a
    /// drawing context; both corners divide by <paramref name="dpiScale"/> for the reason
    /// <see cref="MarqueeToolController.BandFor"/> gives.
    /// </summary>
    public ImmutableArray<PointD> PathFor(CanvasViewState view, double dpiScale)
    {
        if (_points.Count == 0)
            return [];
        double scale = dpiScale > 0 ? dpiScale : 1.0;
        var builder = ImmutableArray.CreateBuilder<PointD>(_points.Count + 1);
        foreach (var p in _points)
        {
            var screen = view.DocumentToScreen(p);
            builder.Add(new PointD(screen.X / scale, screen.Y / scale));
        }
        if (polygonal && _preview is { } preview)
        {
            var screen = view.DocumentToScreen(preview);
            builder.Add(new PointD(screen.X / scale, screen.Y / scale));
        }
        return builder.ToImmutable();
    }

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale)
    {
        var path = PathFor(view, dpiScale);
        if (path.Length < 2)
            return;
        for (int i = 1; i < path.Length; i++)
        {
            dc.DrawLine((float)path[i - 1].X, (float)path[i - 1].Y, (float)path[i].X, (float)path[i].Y, new Color(0, 0, 0), 1f);
        }
        for (int i = 1; i < path.Length; i++)
        {
            dc.DrawLine(
                (float)path[i - 1].X,
                (float)path[i - 1].Y,
                (float)path[i].X,
                (float)path[i].Y,
                new Color(255, 255, 255),
                1f,
                DashStyle.Dash(AntsModel.DashLength, AntsModel.GapLength)
            );
        }
    }

    private bool IsNearFirstPoint(PointD point) => _points.Count >= 3 && Distance(_points[0], point) <= CloseRadiusDoc;

    private static double Distance(PointD a, PointD b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    /// <summary>
    /// The single place <see cref="_points"/> (and so <see cref="PaintsOverlay"/>) clears — reached
    /// from Escape, from <see cref="Deactivate"/>, and from <see cref="Commit"/> whenever it drops too
    /// short a path. None of those three is a pointer move or a document mutation, so none is
    /// otherwise covered by <c>CanvasControl</c>'s own invalidation: a pointer move gates on
    /// <see cref="PaintsOverlay"/>, which this very call is what turns false, and a dropped commit
    /// never reaches the engine to produce the frame that would invalidate on its own behalf.
    /// Centralised here rather than repeated at each call site, so every caller gets it for free.
    /// </summary>
    private void Abandon()
    {
        _points.Clear();
        _preview = null;
        _dragging = false;
        _context?.Invalidate?.Invoke();
    }

    private void Commit()
    {
        var points = _points.ToImmutableArray();
        Abandon();

        // Fewer than three points encloses no area at all, and SetSelectionShapeCommand would treat it
        // as degenerate anyway. Dropping it here means a stray click leaves the existing selection alone
        // instead of clearing it.
        if (points.Length < 3 || _context is null)
            return;

        if (_context.GetSelection?.Invoke() is not { } selection)
        {
            report?.Invoke("Open a picture to select in.");
            return;
        }
        LastOperation = ApplyAsync(selection, SelectionShapeSpec.Polygon(points));
    }

    private async Task ApplyAsync(IDocumentSelectionPort selection, SelectionShapeSpec shape)
    {
        try
        {
            if ((await selection.SetShapeAsync(shape, modes.Latched)).RefusalReason is { } reason)
                report?.Invoke(reason);
        }
        catch (Exception ex)
        {
            report?.Invoke(ex.Message);
        }
    }
}
