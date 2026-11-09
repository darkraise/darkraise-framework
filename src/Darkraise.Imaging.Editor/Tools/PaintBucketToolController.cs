using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Ops.Paint.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The paint bucket (FR-TOOL-06): one click, one region, one undo step.
///
/// <para>No session and no overlay. A bucket has nothing to preview — the whole gesture is a single
/// press, so there is no in-between state for a person to see. That is what makes it a discrete
/// <c>DocumentCommand</c> rather than an interactive session like the gradient beside it.</para>
/// </summary>
public sealed class PaintBucketToolController(ToolId id, BucketOptionsViewModel options, Action<string>? report = null)
    : IToolController
{
    private ToolContext? _context;

    public ToolId Id => id;
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => CursorType.Cross;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) => ToolCursors.PaintBucket;

    public ToolOptionsViewModel? Options => options;

    /// <inheritdoc cref="MarqueeToolController.LastOperation"/>
    public Task LastOperation { get; private set; } = Task.CompletedTask;

    public void Activate(ToolContext context) => _context = context;

    public void Deactivate() => _context = null;

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _context is null)
            return;
        if (_context.GetEdit?.Invoke() is not { } edit)
        {
            report?.Invoke("Open a picture to fill.");
            return;
        }
        if (_context.GetTargetLayer() is not { } target)
        {
            report?.Invoke("Select a layer to fill.");
            return;
        }

        // Rounded toward the pixel the pointer is actually over. The seed names a PIXEL, not a point:
        // a truncating cast would take (7.9, 7.9) to (7, 7) — the pixel above and left of the one under
        // the cursor at the top-left corner of a cell.
        var seed = new PointI((int)Math.Floor(e.Document.X), (int)Math.Floor(e.Document.Y));

        var command = new BucketFillCommand(
            target,
            seed,
            (byte)options.Tolerance,
            options.Contiguous,
            options.SampleAllLayers,
            options.AntiAlias,
            _context.Colors.Foreground,
            (float)options.Opacity,
            _context.GetPaintTarget?.Invoke() ?? Ops.Paint.PaintTargetKind.LayerPixels
        );
        LastOperation = ExecuteAsync(edit, command);
    }

    private async Task ExecuteAsync(Ports.ILayerEditPort edit, BucketFillCommand command)
    {
        try
        {
            var result = await edit.ExecuteAsync(command).ConfigureAwait(true);
            if (!result.Succeeded)
                report?.Invoke(result.Failure?.Message ?? "The fill could not be applied.");
        }
        catch (Exception ex)
        {
            // A click on a locked layer, or outside the canvas, must not take the shell down.
            report?.Invoke(ex.Message);
        }
    }

    public void PointerMove(in CanvasPointerEvent e) { }

    public void PointerUp(in CanvasPointerEvent e) { }

    public string HintFor(KeyModifiers modifiers) => ToolHints.For(Id, modifiers);

    public bool HandleKey(in KeyChord chord) => false;

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
}
