using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

public sealed class HandToolController : IToolController
{
    private ToolContext? _context;
    private PointD? _dragAnchor;

    public ToolId Id => ToolId.Hand;
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => CursorType.Hand;

    public bool IsDragging => _dragAnchor is not null;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        IsDragging ? ToolCursors.HandGrab : ToolCursors.Hand;

    public ToolOptionsViewModel? Options => null;

    public bool WorksOnReadOnlyDocument => true;

    public int ActivateCount { get; private set; }
    public int DeactivateCount { get; private set; }
    public ToolContext? Context => _context;

    public void Activate(ToolContext context)
    {
        _context = context;
        ActivateCount++;
    }

    public void Deactivate()
    {
        _dragAnchor = null;
        DeactivateCount++;
    }

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left)
            return;
        _dragAnchor = e.Physical;
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _dragAnchor is not { } anchor || _context is null)
            return;
        var delta = new PointD(e.Physical.X - anchor.X, e.Physical.Y - anchor.Y);
        _context.SetView(_context.GetView().WithPan(delta));
        _dragAnchor = e.Physical;
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left)
            return;
        _dragAnchor = null;
    }

    public string HintFor(KeyModifiers modifiers) => ToolHints.For(Id, modifiers);

    public bool HandleKey(in KeyChord chord) => false;

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
}
