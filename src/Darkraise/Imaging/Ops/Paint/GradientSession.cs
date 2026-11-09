using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint.Commands;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Ops.Paint;

/// <summary>
/// One live gradient drag (FR-TOOL-06). Asynchronous for the reason <c>IShapeCreateSession</c>'s own
/// remarks give: a preview a person can actually see cannot pretend to be free — each step publishes a
/// volatile revision on the document's writer lane.
/// </summary>
public interface IGradientSession : IInteractiveSession
{
    /// <summary>
    /// Both endpoints, every step. A gradient has no anchor the way a shape drag does: dragging with
    /// the button down moves the END, but a modifier can move the whole axis, so the session carries no
    /// memory of where the drag began and the caller names both points each time.
    /// </summary>
    Task DragToAsync(PointD startPoint, PointD endPoint, CancellationToken ct = default);
}

/// <summary>
/// Previews the gradient by publishing the SAME command the commit will run, built from the pinned
/// baseline. Everything about pinning, previewing, committing and cancelling comes from
/// <see cref="PinnedPreviewSession"/> — deliberately shared with the shape sessions rather than copied,
/// because its reference-count choreography is what a second implementation gets subtly wrong.
/// </summary>
internal sealed class GradientSession : PinnedPreviewSession, IGradientSession
{
    private readonly LayerId _target;
    private readonly GradientSpec _spec;
    private readonly GradientShape _shape;
    private readonly bool _reverse;
    private readonly bool _dither;
    private readonly float _opacity;
    private readonly PaintTargetKind _targetKind;

    private PointD _start;
    private PointD _end; // no drag yet ⇒ start == end ⇒ zero-length ⇒ a flat fill of the first stop

    internal GradientSession(
        Document doc,
        LayerId target,
        GradientSpec spec,
        GradientShape shape,
        bool reverse,
        bool dither,
        float opacity,
        PaintTargetKind targetKind
    )
        : base(doc, "gradient")
    {
        _target = target;
        _spec = spec;
        _shape = shape;
        _reverse = reverse;
        _dither = dither;
        _opacity = opacity;
        _targetKind = targetKind;
    }

    public Task DragToAsync(PointD startPoint, PointD endPoint, CancellationToken ct = default)
    {
        GradientFillCommand command;
        lock (Gate)
        {
            ThrowIfClosed();
            _start = startPoint;
            _end = endPoint;
            command = NewCommand();
        }
        // The SAME command the commit runs, so a preview and the committed result can never disagree
        // about what the drag meant.
        return PreviewAsync(command, ct);
    }

    public override void Update(in InteractiveInputValue input)
    {
        if (input.Point is { } p)
            _ = DragToAsync(_start, p);
    }

    public override Task<CommandResult> CommitAsync(CancellationToken ct = default)
    {
        GradientFillCommand command;
        lock (Gate)
        {
            ThrowIfClosed();
            Terminated = true;
            command = NewCommand();
        }
        // The base republishes the pinned baseline before executing, which is what stops the gradient
        // landing a second time on top of its own last preview.
        return Commit(command, ct);
    }

    private GradientFillCommand NewCommand() =>
        new(
            _target,
            _spec,
            new GradientPlacement
            {
                Shape = _shape,
                Start = _start,
                End = _end,
                Units = GradientUnits.Document,
                Reverse = _reverse,
                Dither = _dither,
            },
            _opacity,
            _targetKind
        );
}
