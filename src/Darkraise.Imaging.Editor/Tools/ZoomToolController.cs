using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

public sealed class ZoomToolController : IToolController
{
    private ToolContext? _context;

    public ToolId Id => ToolId.Zoom;
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => CursorType.Cross;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        (modifiers & KeyModifiers.Alt) != 0 ? ToolCursors.ZoomOut : ToolCursors.ZoomIn;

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

    public void Deactivate() => DeactivateCount++;

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _context is null)
            return;
        var steps = (e.Modifiers & KeyModifiers.Alt) != 0 ? -1 : 1;
        _context.SetView(_context.GetView().WithZoomAtCursor(steps, e.Physical));
    }

    public void PointerMove(in CanvasPointerEvent e) { }

    public void PointerUp(in CanvasPointerEvent e) { }

    public string HintFor(KeyModifiers modifiers) => ToolHints.For(Id, modifiers);

    public bool HandleKey(in KeyChord chord) => false;

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
}
