using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The gradient tool (FR-TOOL-06): press, drag, release. The ramp appears while it is being dragged,
/// because each step publishes a volatile revision the compositor draws like any other content — so
/// this tool paints no overlay of its own, exactly as the Shapes tool does not.
/// </summary>
public sealed class GradientToolController(ToolId id, GradientOptionsViewModel options, Action<string>? report = null)
    : IToolController
{
    private ToolContext? _context;
    private IGradientHandle? _session;
    private PointD _anchor;
    private PointD _latest;

    /// <summary>
    /// The preview currently in flight. A drag step is an O(region) fill on the document's writer lane,
    /// which serialises but does NOT coalesce — and unlike the brush there is no dab mailbox dropping
    /// stale steps. So a move arriving while one is still running is DISCARDED rather than queued: the
    /// next move carries a fresher point anyway, and queueing would leave a fast drag working through
    /// one full-layer fill per mouse event long after the button came up.
    /// </summary>
    private Task _preview = Task.CompletedTask;

    private Task _pendingCommit = Task.CompletedTask;

    public ToolId Id => id;
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => CursorType.Cross;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) => ToolCursors.Cross;

    public ToolOptionsViewModel? Options => options;

    /// <inheritdoc cref="MarqueeToolController.LastOperation"/>
    public Task LastOperation => _pendingCommit;

    /// <summary>Whether a drag is open — the seam the on-screen check reads.</summary>
    public bool HasLiveGesture => _session is not null;

    public void Activate(ToolContext context) => _context = context;

    /// <summary>
    /// Switching away DISCARDS an in-progress drag rather than committing it, for the Shapes tool's
    /// reason: a half-dragged gradient is a gesture nobody finished, and committing it would lay down a
    /// ramp of whatever length the pointer happened to have reached.
    /// </summary>
    public void Deactivate()
    {
        Cancel();
        _context = null;
    }

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _context is null || _session is not null)
            return;
        if (!_pendingCommit.IsCompleted)
        {
            report?.Invoke("Finishing the previous gradient.");
            return;
        }
        if (_context.GetGradient?.Invoke() is not { } port)
        {
            report?.Invoke("Open a picture to draw a gradient on.");
            return;
        }
        if (_context.GetTargetLayer() is not { } target)
        {
            report?.Invoke("Select a layer to draw a gradient on.");
            return;
        }

        _anchor = e.Document;
        _latest = e.Document;
        _session = port.BeginGradient(
            target,
            options.BuildSpec(_context.Colors.Foreground, _context.Colors.Background),
            options.Shape,
            options.Reverse,
            options.Dither,
            (float)options.Opacity,
            _context.GetPaintTarget?.Invoke() ?? PaintTargetKind.LayerPixels
        );
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        if (_session is not { } session)
            return;
        _latest = e.Document;
        if (!_preview.IsCompleted)
            return; // see _preview: latest-wins, and the next move carries a fresher point
        _preview = session.DragToAsync(_anchor, _latest);
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _session is not { } session)
            return;
        _session = null;
        _latest = e.Document;
        _pendingCommit = CommitAsync(session, _anchor, _latest);
    }

    /// <summary>
    /// The release point is sent BEFORE committing, and the in-flight preview is awaited first. Without
    /// that, a drag whose last move was discarded by the throttle above would commit the ramp the
    /// second-to-last sample described rather than the one the button came up on.
    /// </summary>
    private async Task CommitAsync(IGradientHandle session, PointD anchor, PointD release)
    {
        try
        {
            await _preview.ConfigureAwait(true);
            await session.DragToAsync(anchor, release).ConfigureAwait(true);
            var result = await session.CommitAsync().ConfigureAwait(true);
            if (!result.Succeeded)
                report?.Invoke(result.Failure?.Message ?? "The gradient could not be applied.");
        }
        catch (Exception ex)
        {
            report?.Invoke(ex.Message);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
            _preview = Task.CompletedTask;
        }
    }

    public string HintFor(KeyModifiers modifiers) => ToolHints.For(Id, modifiers);

    public bool HandleKey(in KeyChord chord)
    {
        if (!chord.Equals(KeyChord.Parse("Escape")) || _session is null)
            return false;
        Cancel();
        _context?.Invalidate?.Invoke();
        return true;
    }

    private void Cancel()
    {
        if (_session is not { } session)
            return;
        _session = null;
        session.Cancel();
        // AsTask consumes the ValueTask exactly once (CA2012). Nothing awaits it: cancelling is
        // synchronous from the caller's point of view, and the session's own Cancel has already
        // restored and announced by the time this runs.
        _ = session.DisposeAsync().AsTask();
        _preview = Task.CompletedTask;
    }

    /// <summary>Nothing to draw: the ramp a person sees mid-drag is the document itself.</summary>
    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
}
