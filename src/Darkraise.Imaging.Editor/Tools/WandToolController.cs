using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// Magic wand (FR-SEL-03). The smallest controller in this version: <c>WandSelectCommand</c> and
/// <see cref="WandOptionsViewModel"/> both already existed and were constructed by nothing, so all that
/// was missing was the click that reaches them.
/// </summary>
public sealed class WandToolController(
    ToolId id,
    WandOptionsViewModel options,
    SelectionModeState modes,
    Action<string>? report = null
) : IToolController
{
    private ToolContext? _context;

    public ToolId Id => id;
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => CursorType.Cross;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        ToolCursors.ForSelection(ToolCursors.Wand, SelectionModeState.Resolve(modes.Mode, modifiers));

    public ToolOptionsViewModel? Options => options;

    /// <inheritdoc cref="MarqueeToolController.LastOperation"/>
    public Task LastOperation { get; private set; } = Task.CompletedTask;

    public void Activate(ToolContext context) => _context = context;

    public void Deactivate() => _context = null;

    public void PointerDown(in CanvasPointerEvent e)
    {
        // The mode is latched on the way down, like every other selection tool, so a modifier released
        // between press and release cannot change what the click does.
        if (e.Button == PointerButton.Left && _context is not null)
            modes.Latch(e.Modifiers);
    }

    public void PointerMove(in CanvasPointerEvent e) { }

    public void PointerUp(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _context is null)
            return;

        if (_context.GetSelection?.Invoke() is not { } selection)
        {
            report?.Invoke("Open a picture to select in.");
            return;
        }

        var spec = new WandSpec
        {
            Tolerance = options.Tolerance,
            Contiguous = options.Contiguous,
            SampleAllLayers = options.SampleAllLayers,
            TargetLayer = _context.GetTargetLayer(),
        };
        LastOperation = ApplyAsync(selection, e.Document, spec);
    }

    /// <summary>A click nobody finished selects nothing.</summary>
    public void PointerInterrupted(in CanvasPointerEvent e) { }

    public string HintFor(KeyModifiers modifiers) => ToolHints.Selection("Click", modes.Mode, modifiers);

    public bool HandleKey(in KeyChord chord) => false;

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }

    private async Task ApplyAsync(IDocumentSelectionPort selection, Darkraise.Imaging.Primitives.PointD point, WandSpec spec)
    {
        try
        {
            if ((await selection.WandAsync(point, spec, modes.Latched)).RefusalReason is { } reason)
                report?.Invoke(reason);
        }
        catch (Exception ex)
        {
            report?.Invoke(ex.Message);
        }
    }
}
