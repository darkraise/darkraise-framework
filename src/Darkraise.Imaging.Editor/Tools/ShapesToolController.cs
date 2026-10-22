using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Vector;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The Shapes tool (FR-TXT-06/07, and the half of FR-DOC-11 v0.12 left open). Press, drag, release:
/// a rectangle, an ellipse or a line, visible while it is being drawn.
///
/// <para><b>No overlay of its own.</b> Unlike the crop and type tools, this one paints nothing —
/// the shape a person sees mid-drag is the DOCUMENT, published as a volatile preview revision the
/// compositor draws like any other shape layer. That is why <see cref="IToolController.PaintsOverlay"/> stays false:
/// there is no second copy of the geometry to keep in step with the first.</para>
///
/// <para><b>Modifiers are read per drag step, not latched at the press.</b> Photoshop lets a person
/// press Shift partway through a drag and have the shape square up from that moment, so the state
/// lives in the event rather than in a field set on the way down.</para>
/// </summary>
public sealed class ShapesToolController : IToolController
{
    private readonly ToolId _id;
    private readonly ShapeOptionsViewModel _options;
    private readonly Action<string>? _report;

    private ToolContext? _context;
    private IShapeCreateHandle? _create;
    private IShapeEditHandle? _edit;
    private PointD _createAnchor;

    /// <summary>The create drag's width and height in document pixels, as the engine is about to draw them.</summary>
    private SizeD? _createExtent;

    /// <summary>
    /// The last gesture's outstanding work, so a test can await what a pointer event started. Every
    /// pointer entry point is void — the framework calls them from its own input pump — so without
    /// this a test would have to sleep.
    /// </summary>
    public Task LastOperation { get; private set; } = Task.CompletedTask;

    public ShapesToolController(ToolId id, ShapeOptionsViewModel options, Action<string>? report = null)
    {
        _id = id;
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _report = report;
    }

    public ToolId Id => _id;

    public CursorType SystemCursor => CursorType.Cross;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) => ToolCursors.Cross;

    public CustomCursor? Cursor => null;

    public ToolOptionsViewModel? Options => _options;

    /// <summary>Whether a create or edit session is open — the seam the on-screen check reads.</summary>
    public bool HasLiveGesture => _create is not null || _edit is not null;

    public CanvasReadout? Readout =>
        _create is not null && _createExtent is { } extent
            ? CanvasReadout.ForSize(extent.Width, extent.Height, LengthUnits.Of(_context))
            : null;

    public void Activate(ToolContext context) => _context = context;

    /// <summary>
    /// Switching away DISCARDS an in-progress drag rather than committing it, which is the opposite of
    /// the type tool and right for the opposite reason. A half-typed word is content someone authored
    /// and would lose; a half-dragged rectangle is a gesture nobody has finished, and committing it
    /// would leave a shape of whatever size the pointer happened to be at.
    /// </summary>
    public void Deactivate()
    {
        _create?.Cancel();
        _edit?.Cancel();
        Release();
    }

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _context is null)
            return;

        // A double-click re-enters an existing shape instead of starting a new one, so the two gestures
        // never overlap: the second click of the pair would otherwise begin a create at the same point.
        if (e.ClickCount >= 2)
        {
            BeginEdit();
            return;
        }

        if (HasLiveGesture)
            return; // a gesture is already live; a second press is not a second shape

        if (_context.GetShapes?.Invoke() is not { } port)
            return;

        _create = port.BeginCreate(_options.ToDescriptor(), e.Document);
        _createAnchor = e.Document;
        _createExtent = null;
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        if (_create is not { } create)
            return;
        // The DRAGGED corner snaps; the anchor does not. That is what makes a rectangle line up with a
        // guide a person put there — and leaving the anchor alone means a drag started deliberately away
        // from a target stays where it was started.
        var point = _context?.Snap?.Invoke(e.Document) ?? e.Document;
        // Read from THIS event: a person may press or release Shift partway through a drag, and the
        // shape must follow from that moment rather than from whatever held at the press.
        bool constrain = (e.Modifiers & KeyModifiers.Shift) != 0;
        bool fromCentre = (e.Modifiers & KeyModifiers.Alt) != 0;
        // The engine's own rules (ShapeGeometryOps): Shift snaps a line's direction to 45 degrees and keeps its
        // length, and squares any other shape; Alt grows the shape about the anchor.
        double dx = point.X - _createAnchor.X;
        double dy = point.Y - _createAnchor.Y;
        if (constrain && _options.Kind == ShapeKind.Line)
        {
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length > 0)
            {
                double snapped = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
                dx = length * Math.Cos(snapped);
                dy = length * Math.Sin(snapped);
            }
        }
        else if (constrain)
            dx = dy = Math.Max(Math.Abs(dx), Math.Abs(dy));
        double factor = fromCentre ? 2 : 1;
        _createExtent = new SizeD(Math.Abs(dx) * factor, Math.Abs(dy) * factor);
        Track(create.DragToAsync(point, constrain, fromCentre));
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left)
            return;
        if (_create is not { } create)
            return;
        _create = null;
        // A click with no movement commits nothing: the engine command treats a degenerate geometry as
        // a no-op returning its input revision, so this needs no drag-distance rule of its own.
        Track(CommitAndReleaseAsync(create));
    }

    /// <summary>Nothing to draw: the shape a person sees mid-drag is the document itself.</summary>
    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }

    public string HintFor(KeyModifiers modifiers) => ToolHints.For(Id, modifiers);

    public bool HandleKey(in KeyChord chord)
    {
        if (!chord.Equals(KeyChord.Parse("Escape")) || !HasLiveGesture)
            return false;
        Deactivate();
        _context?.Invalidate?.Invoke();
        return true;
    }

    private void BeginEdit()
    {
        if (_context?.GetShapes?.Invoke() is not { } port)
            return;
        if (_context.GetTargetLayer?.Invoke() is not { } layer)
            return;

        var start = port.BeginEdit(layer);
        if (start.Handle is not { } handle)
        {
            // Said out loud rather than swallowed: double-clicking a photograph and getting silence
            // reads as a broken tool. The type tool established the same rule for the same reason.
            _report?.Invoke(
                start.Refusal switch
                {
                    ShapeEditRefusal.NotAShape => "That layer is not a shape.",
                    ShapeEditRefusal.Locked => "That layer is locked.",
                    _ => "That layer is no longer there.",
                }
            );
            return;
        }

        _edit = handle;
        // Show what is on the picture, not what the strip last held, or the first control a person
        // touches would rewrite the rest of the shape from stale defaults.
        _options.LoadFrom(handle.Content);
    }

    /// <summary>Applies the strip's current settings to the shape being edited.</summary>
    public void ApplyOptionsToLiveEdit()
    {
        if (_edit is not { } edit)
            return;
        Track(edit.SetContentAsync(_options.ToContent(edit.Content.Geometry)));
    }

    /// <summary>Commits an open edit session — the counterpart to <see cref="BeginEdit"/>.</summary>
    public void CommitEdit()
    {
        if (_edit is not { } edit)
            return;
        _edit = null;
        Track(CommitAndReleaseAsync(edit));
    }

    private async Task CommitAndReleaseAsync(IShapeCreateHandle handle)
    {
        try
        {
            var result = await handle.CommitAsync().ConfigureAwait(true);
            if (!result.Succeeded && result.Failure is { } failure)
                _report?.Invoke(failure.Message);
        }
        finally
        {
            await handle.DisposeAsync().ConfigureAwait(true);
        }
    }

    private async Task CommitAndReleaseAsync(IShapeEditHandle handle)
    {
        try
        {
            var result = await handle.CommitAsync().ConfigureAwait(true);
            if (!result.Succeeded && result.Failure is { } failure)
                _report?.Invoke(failure.Message);
        }
        finally
        {
            await handle.DisposeAsync().ConfigureAwait(true);
        }
    }

    private void Release()
    {
        var create = _create;
        var edit = _edit;
        _create = null;
        _edit = null;
        if (create is not null)
            Track(create.DisposeAsync().AsTask());
        if (edit is not null)
            Track(edit.DisposeAsync().AsTask());
    }

    /// <summary>
    /// Chains onto <see cref="LastOperation"/> rather than replacing it, so a test awaiting the handle
    /// after a press-drag-release sees ALL of it. Replacing would leave the drag's publish racing the
    /// commit's assertion.
    /// </summary>
    private void Track(Task work) => LastOperation = LastOperation.IsCompleted ? work : ChainAsync(LastOperation, work);

    private static async Task ChainAsync(Task first, Task second)
    {
        try
        {
            await first.ConfigureAwait(true);
        }
        catch
        {
            // The earlier step reports its own faults; this chain exists for ordering, not handling.
        }
        await second.ConfigureAwait(true);
    }
}
