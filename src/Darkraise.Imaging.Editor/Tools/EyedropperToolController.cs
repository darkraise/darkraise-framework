using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// Samples the composited document into a colour well. Alt targets the background well, matching the
/// modifier every other tool uses for its inverse.
/// </summary>
public sealed class EyedropperToolController : IToolController
{
    private ToolContext? _context;
    private bool _sampling;

    public ToolId Id => ToolId.Eyedropper;
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => CursorType.Cross;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) => ToolCursors.Eyedropper;

    public ToolOptionsViewModel? Options => null;

    public bool WorksOnReadOnlyDocument => true;

    public void Activate(ToolContext context) => _context = context;

    public void Deactivate()
    {
        _sampling = false;
        _context = null;
    }

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left)
            return;
        _sampling = true;
        Sample(e);
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        if (_sampling)
            Sample(e);
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left)
            return;
        _sampling = false;
    }

    public string HintFor(KeyModifiers modifiers) => ToolHints.For(Id, modifiers);

    public bool HandleKey(in KeyChord chord) => false;

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }

    private void Sample(in CanvasPointerEvent e)
    {
        if (_context?.GetPaint()?.SampleColor(e.Document) is not { } sampled)
            return;
        if ((e.Modifiers & KeyModifiers.Alt) != 0)
            _context.Colors.Background = sampled;
        else
            _context.Colors.Foreground = sampled;
    }
}
