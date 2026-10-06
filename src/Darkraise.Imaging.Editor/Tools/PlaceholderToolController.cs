using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// Occupies a rail slot whose real controller belongs to a later stage (docs 04/05/07/08). It selects,
/// highlights and reports a cursor, and does nothing on pointer input, so the rail is complete and the
/// shell never has to special-case an absent tool.
/// </summary>
public sealed class PlaceholderToolController(ToolId id) : IToolController
{
    public ToolId Id => id;
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => CursorType.Arrow;
    public ToolOptionsViewModel? Options => null;

    public void Activate(ToolContext context) { }

    public void Deactivate() { }

    public void PointerDown(in CanvasPointerEvent e) { }

    public void PointerMove(in CanvasPointerEvent e) { }

    public void PointerUp(in CanvasPointerEvent e) { }

    public bool HandleKey(in KeyChord chord) => false;

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
}
