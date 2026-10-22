using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// Brush, pencil and eraser. One class because FR-TOOL-02 has them share the engine and differ only in
/// <see cref="BrushToolKind"/> — three classes would be three copies of one gesture.
/// </summary>
public sealed class BrushToolController(
    ToolId id,
    BrushToolKind kind,
    BrushOptionsViewModel options,
    Action<string>? report = null,
    Action? onColorSettled = null
) : IToolController
{
    private ToolContext? _context;
    private IStrokeHandle? _stroke;
    private Task? _pendingCommit;

    public ToolId Id => id;
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => CursorType.Cross;
    public ToolOptionsViewModel? Options => options;

    /// <summary>The pointer in document space, or null when it is off the canvas. Drives the outline.</summary>
    public PointD? HoverPoint { get; private set; }

    /// <summary>
    /// A stroke is live, or the last one has not finished committing. Q waits for it (v0.34 D101): an exit
    /// queued ahead of the commit would make the commit fail and bring the mode back.
    /// </summary>
    public bool IsStroking => _stroke is not null || _pendingCommit is { IsCompleted: false };

    public void Activate(ToolContext context) => _context = context;

    public void Deactivate()
    {
        CancelStroke();
        HoverPoint = null;
        // Before _context is dropped, and for CropToolController.Deactivate's reason: a tool switch
        // repaints nothing by itself, and the rail chord that switches never reaches the canvas's own
        // dispatch guard — without this, an outline ring drawn at the moment of the switch would stay
        // over the picture under whichever tool becomes active next.
        _context?.Invalidate?.Invoke();
        _context = null;
    }

    public void PointerLeave() => HoverPoint = null;

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _context is null)
            return;

        // InteractiveSession.CommitAsync awaits a drain loop and the write queue, so it is genuinely
        // slow: a stroke started while the previous one is still committing would pin the first
        // stroke's still-volatile preview revision as its own baseline, and the first commit would
        // then fold its surface over the target layer, discarding the second stroke entirely with no
        // error. Refusing here — rather than racing the engine — is the only place this can be caught.
        if (_pendingCommit is { IsCompleted: false })
        {
            report?.Invoke("Finishing the previous stroke.");
            return;
        }
        _pendingCommit = null;

        // Document.BeginBrushStroke has no concurrent-session guard (only the generic
        // BeginInteractive<TValue> CAS does), so a second PointerDown without an intervening
        // PointerUp must cancel the live stroke itself rather than rely on the engine to refuse it.
        CancelStroke();

        // Both branches speak. A press that does nothing and says nothing reads as a broken brush, and
        // the two causes want different answers from the user, so they are reported separately rather
        // than sharing one vague line.
        var paint = _context.GetPaint();
        if (paint is null)
        {
            report?.Invoke("Open a picture to paint on.");
            return;
        }

        // FR-SEL-08: in Quick Mask the stroke paints the document's selection, which belongs to no layer, so
        // neither the panel's selected layer nor its mask focus has a say (v0.34 D92).
        bool quickMask = _context.IsQuickMask?.Invoke() ?? false;
        LayerId? target = null;
        if (!quickMask)
        {
            if (_context.GetTargetLayer() is not { } layer)
            {
                report?.Invoke("Select a layer to paint on.");
                return;
            }
            target = layer;
        }

        var start = paint.BeginStroke(
            new StrokeSpec
            {
                Tool = kind,
                Brush = BuildParameters(),
                TargetLayer = target,
                Target = quickMask
                    ? PaintTargetKind.SelectionMask
                    : _context.GetPaintTarget?.Invoke() ?? PaintTargetKind.LayerPixels,
                Foreground = _context.Colors.Foreground,
                Background = _context.Colors.Background,
            }
        );

        if (start.RefusalReason is { } reason)
        {
            report?.Invoke(reason);
            return;
        }

        _stroke = start.Handle;
        _stroke?.Extend(e.Document);
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        HoverPoint = e.Document;
        _stroke?.Extend(e.Document);
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _stroke is not { } stroke)
            return;

        _stroke = null;
        // Fire-and-forget is correct here and nowhere else in this file: the commit is the engine's
        // own async write, and blocking the UI thread on it would stall the frame that shows the
        // finished stroke. The task is still held in _pendingCommit so PointerDown can refuse a new
        // stroke while this one is still in flight (see the comment there).
        _pendingCommit = CommitAsync(stroke);
    }

    public string HintFor(KeyModifiers modifiers) => ToolHints.For(Id, modifiers);

    public bool HandleKey(in KeyChord chord)
    {
        if (chord is { KeyCode: 0x1B, Ctrl: false, Shift: false, Alt: false } && _stroke is not null)
        {
            CancelStroke();
            return true;
        }
        return false;
    }

    /// <summary>
    /// Below this a zoomed-out outline would shrink to a single pixel or nothing at all, leaving the
    /// pointer with no visible cursor. Clamped rather than hidden so the outline never disappears.
    /// In logical pixels (DIPs), the unit <see cref="OutlineFor"/> returns in, not physical device
    /// pixels.
    /// </summary>
    public const double MinOutlineRadiusPx = 3.0;

    public bool PaintsOverlay => true;

    /// <summary>
    /// Whether the tip is too small on screen for its outline (spec §4): its radius would be raised to
    /// <see cref="MinOutlineRadiusPx"/>, so the tool's glyph shows instead of the outline and the cross.
    /// Independent of the hover point, because the cursor is decided before the pointer moves.
    /// </summary>
    public bool IsTipClamped(CanvasViewState view, double dpiScale) =>
        options.Size / 2.0 * view.Scale / dpiScale < MinOutlineRadiusPx;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        IsTipClamped(view, dpiScale) ? ToolCursors.TipFor(id) : ToolCursors.Cross;

    /// <summary>
    /// The outline in DIPs — the unit <see cref="IDrawingContext"/> draws in — or null when the
    /// pointer is off the canvas. Kept separate from <see cref="PaintOverlay"/> so the scaling math can
    /// be asserted without a drawing context.
    ///
    /// <para>
    /// <see cref="CanvasViewState.DocumentToScreen"/> and <c>options.Size / 2.0 * view.Scale</c> are both in
    /// PHYSICAL device pixels (<see cref="CanvasViewState"/>'s own doc comment), so both the centre and
    /// the radius are divided by <paramref name="dpiScale"/> here before this returns — a control drawn
    /// straight from <see cref="CanvasViewState.DocumentToScreen"/> with no such division would land
    /// off the pointer, and would be too large, by exactly the DPI factor above 100% scaling.
    /// </para>
    /// </summary>
    public (PointD Center, double RadiusPx)? OutlineFor(CanvasViewState view, double dpiScale)
    {
        if (HoverPoint is not { } point)
            return null;
        var physicalCenter = view.DocumentToScreen(point);
        var physicalRadius = options.Size / 2.0 * view.Scale;
        var center = new PointD(physicalCenter.X / dpiScale, physicalCenter.Y / dpiScale);
        var radius = Math.Max(physicalRadius / dpiScale, MinOutlineRadiusPx);
        return (center, radius);
    }

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale)
    {
        if (IsTipClamped(view, dpiScale) || OutlineFor(view, dpiScale) is not { } outline)
            return;
        dc.DrawEllipse(
            (float)(outline.Center.X - outline.RadiusPx),
            (float)(outline.Center.Y - outline.RadiusPx),
            (float)(outline.RadiusPx * 2),
            (float)(outline.RadiusPx * 2),
            new Color(255, 255, 255),
            1f
        );
    }

    private async Task CommitAsync(IStrokeHandle stroke)
    {
        try
        {
            await stroke.CommitAsync();
            // FR-UI-17's settle point, named by v0.5's own findings and unwired until now: a colour
            // counts as "chosen" once a stroke made with it has committed. The eraser is excluded
            // because it paints no colour — pushing the foreground onto the recents ring for an erase
            // would record a choice nobody made.
            if (kind != BrushToolKind.Eraser)
                onColorSettled?.Invoke();
        }
        catch (Exception ex)
        {
            // A faulted commit otherwise surfaces only at TaskScheduler.UnobservedTaskException on a
            // later GC — logged, never shown — while Dispose still releases the pin without
            // republishing the baseline, so the canvas keeps paint with no history entry behind it.
            report?.Invoke(ex.Message);
        }
        finally
        {
            stroke.Dispose();
        }
    }

    private void CancelStroke()
    {
        var stroke = _stroke;
        _stroke = null;
        stroke?.Cancel();
        stroke?.Dispose();
    }

    private BrushParameters BuildParameters() => options.ToBrushParameters();
}
