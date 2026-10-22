using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The Move tool (FR-XFRM-09): drag the active layer, or the floating contents of the active selection;
/// nudge by one document pixel with an arrow key and by ten with Shift; Alt-drag duplicates first. With
/// <see cref="MoveOptionsViewModel.AutoSelect"/> on, a click first re-targets the panel's selection onto
/// the topmost layer whose pixels are opaque there.
/// </summary>
public sealed class MoveToolController(ToolId id, MoveOptionsViewModel options, Action<string>? report = null) : IToolController
{
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;

    /// <summary>Shift+arrow, per FR-XFRM-09.</summary>
    private const int CoarseNudgePx = 10;

    private ToolContext? _context;
    private IGestureHandle? _gesture;
    private bool _duplicateFirst;
    private PointD _anchor;
    private Task? _pendingCommit;

    /// <summary>The live gesture's offset from its press, in whole document pixels.</summary>
    private PointI? _moved;

    public ToolId Id => id;
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => CursorType.Arrow;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        (_gesture is not null ? _duplicateFirst : (modifiers & KeyModifiers.Alt) != 0)
            ? ToolCursors.MoveDuplicate
            : ToolCursors.Move;

    /// <summary>FR-XFRM-09's auto-select-topmost toggle, rendered by <c>ToolOptionsBarView</c>.</summary>
    public ToolOptionsViewModel? Options => options;

    /// <inheritdoc cref="MarqueeToolController.LastOperation"/>
    public Task LastOperation => _pendingCommit ?? Task.CompletedTask;

    public CanvasReadout? Readout =>
        _gesture is not null && _moved is { } moved ? CanvasReadout.ForOffset(moved.X, moved.Y, LengthUnits.Of(_context)) : null;

    public void Activate(ToolContext context) => _context = context;

    public void Deactivate()
    {
        CancelGesture();
        _context = null;
    }

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _context is null)
            return;

        // InteractiveSession.CommitAsync awaits a drain loop and the write queue, so a gesture started
        // while the previous one is still committing would pin the first one's still-volatile preview
        // revision as its own baseline — the reason BrushToolController refuses the same way at :54-59.
        if (_pendingCommit is { IsCompleted: false })
        {
            report?.Invoke("Finishing the previous move.");
            return;
        }
        _pendingCommit = null;
        CancelGesture();

        if (_context.GetTransform?.Invoke() is not { } transform)
        {
            report?.Invoke("Open a picture to move something in.");
            return;
        }

        // Resolved and applied BEFORE GetTargetLayer below, so an auto-selected layer is what this same
        // gesture actually moves rather than what the panel happened to hold before the click.
        if (options.AutoSelect && transform.HitTestTopmost(e.Document) is { } hit)
            _context.SelectLayer?.Invoke(hit);

        if (_context.GetTargetLayer() is not { } target)
        {
            report?.Invoke("Select a layer to move.");
            return;
        }

        var start = transform.BeginMove(
            new MoveSpec
            {
                Target = target,
                // Read at pointer-down only. Alt released mid-drag must not turn a duplicate-and-move
                // back into a plain move: the engine lifts the copy once, at begin.
                DuplicateFirst = (e.Modifiers & KeyModifiers.Alt) != 0,
                FloatSelectionContents = _context.GetSelection?.Invoke()?.HasSelection ?? false,
            }
        );
        if (start.RefusalReason is { } reason)
        {
            report?.Invoke(reason);
            return;
        }
        _gesture = start.Handle;
        _duplicateFirst = (e.Modifiers & KeyModifiers.Alt) != 0;
        _anchor = e.Document;
        _moved = null;
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        // The engine wants the TOTAL offset from the gesture's start, not a per-move increment: the
        // session coalesces latest-wins and rebuilds one command from whatever delta it last saw.
        if (_gesture is not { } gesture)
            return;
        var delta = Delta(_anchor, Snapped(e));
        gesture.UpdateDelta(delta);
        _moved = delta;
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _gesture is not { } gesture)
            return;
        _gesture = null;
        gesture.UpdateDelta(Delta(_anchor, Snapped(e)));
        _pendingCommit = CommitAsync(gesture);
    }

    /// <summary>
    /// The DESTINATION snaps, not the anchor (FR-UI-09). Snapping where the drag is going is what puts
    /// the thing being moved onto a guide; snapping where it started would only shift the whole gesture
    /// by however far the press missed a target by.
    /// </summary>
    private PointD Snapped(in CanvasPointerEvent e) => _context?.Snap?.Invoke(e.Document) ?? e.Document;

    public string HintFor(KeyModifiers modifiers) => ToolHints.For(Id, modifiers);

    public bool HandleKey(in KeyChord chord)
    {
        if (chord.Ctrl || chord.Alt)
            return false;
        var step = chord.KeyCode switch
        {
            VkLeft => new PointI(-1, 0),
            VkRight => new PointI(1, 0),
            VkUp => new PointI(0, -1),
            VkDown => new PointI(0, 1),
            _ => default,
        };
        if (step == default)
            return false;

        int scale = chord.Shift ? CoarseNudgePx : 1;
        Nudge(new PointI(step.X * scale, step.Y * scale));
        return true;
    }

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }

    /// <summary>
    /// Each nudge is its own begin-update-commit cycle, so FR-HIST-01's "moves are single undo steps"
    /// holds per press rather than per burst of presses.
    /// </summary>
    private void Nudge(PointI delta)
    {
        if (_context is null || _pendingCommit is { IsCompleted: false })
            return;
        _pendingCommit = null;

        if (_context.GetTransform?.Invoke() is not { } transform)
        {
            report?.Invoke("Open a picture to move something in.");
            return;
        }
        if (_context.GetTargetLayer() is not { } target)
        {
            report?.Invoke("Select a layer to move.");
            return;
        }

        var start = transform.BeginMove(
            new MoveSpec { Target = target, FloatSelectionContents = _context.GetSelection?.Invoke()?.HasSelection ?? false }
        );
        if (start.RefusalReason is { } reason)
        {
            report?.Invoke(reason);
            return;
        }
        if (start.Handle is not { } handle)
            return;
        handle.UpdateDelta(delta);
        _pendingCommit = CommitAsync(handle);
    }

    private static PointI Delta(PointD anchor, PointD current) =>
        new(
            (int)Math.Round(current.X - anchor.X, MidpointRounding.AwayFromZero),
            (int)Math.Round(current.Y - anchor.Y, MidpointRounding.AwayFromZero)
        );

    private async Task CommitAsync(IGestureHandle gesture)
    {
        try
        {
            var result = await gesture.CommitAsync();
            if (!result.Succeeded)
                report?.Invoke(result.Failure?.Message ?? "The move could not be applied.");
        }
        catch (Exception ex)
        {
            // A faulted commit otherwise surfaces only at TaskScheduler.UnobservedTaskException on a
            // later GC — logged, never shown — while Dispose still releases the pin without republishing
            // the baseline, so the canvas keeps a move with no history entry behind it.
            report?.Invoke(ex.Message);
        }
        finally
        {
            gesture.Dispose();
        }
    }

    private void CancelGesture()
    {
        var gesture = _gesture;
        _gesture = null;
        gesture?.Cancel();
        gesture?.Dispose();
    }
}
