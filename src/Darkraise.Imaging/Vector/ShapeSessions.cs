using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Vector;

// On-canvas shape create/edit (doc 07 §Shape model, §On-canvas editing). A live gesture builds a parametric
// shape, shows a self-rasterized preview (the compositor still skips shape layers), and folds into exactly
// one undo entry at commit. Mirrors the text-edit precedent: the session pins the pre-session revision as its
// commit-builds-on / cancel-restores baseline, previews are latest-wins (each DragTo replaces the last), and
// pin/preview surfaces release exactly once on dispose.

public enum ShapeKind : byte
{
    Rectangle,
    Ellipse,
    Line,
}

// Standalone descriptor (InteractiveDescriptor is a readonly record struct and cannot be a base — the same
// reason MoveDescriptor/TextEditDescriptor stand alone). Fill/Stroke live in the produced ShapeContent.
// StartCap/EndCap apply only to ShapeKind.Line (LineGeometry carries the arrowheads); they default to None.
public sealed record ShapeCreateDescriptor(
    ShapeKind Kind,
    PaintSpec? Fill,
    ShapeStroke? Stroke,
    ArrowheadSpec StartCap = default,
    ArrowheadSpec EndCap = default,
    // Rectangles only, and ignored by the other kinds. Added in v0.14: without it Build hardcoded a
    // radius of 0, so a rounded rectangle could only be made by creating a square-cornered one and
    // then editing it — the options strip's radius silently did nothing on the way in.
    double CornerRadius = 0
)
{
    internal string LayerName =>
        Kind switch
        {
            ShapeKind.Rectangle => "Rectangle",
            ShapeKind.Ellipse => "Ellipse",
            ShapeKind.Line => "Line",
            _ => "Shape",
        };

    internal string DisplayName => "Add " + LayerName;
}

// DragTo/SetContent are ASYNC because publishing a preview is writer-lane work. The synchronous
// signatures they replace were only sustainable while the preview was self-rasterized into a surface
// InteractiveContext.PublishPreview discarded — nothing had to reach the document at all, so nothing had
// to be awaited. A preview a person can actually see cannot pretend to be free.
public interface IShapeCreateSession : IInteractiveSession
{
    Task DragToAsync(PointD point, bool constrain, bool fromCenter, CancellationToken ct = default);
}

public interface IShapeEditSession : IInteractiveSession
{
    /// <summary>
    /// The target's content as it stands. An options strip re-entering a layer the app never authored
    /// has no other way to show what is actually on the picture.
    /// </summary>
    ShapeContent Content { get; }

    Task SetContentAsync(ShapeContent content, CancellationToken ct = default);
    Task SetCornerRadiusAsync(double radius, CancellationToken ct = default);
}

// Pure geometry construction for the drag gesture. Kept internal-static so both the create session and its
// commit share one definition.
internal static class ShapeGeometryOps
{
    private const double DegenerateEpsilon = 1e-6;

    // Bounding rect for a rectangle/ellipse drag. constrain forces a square (side = the larger delta,
    // extended in the drag direction); fromCenter treats the anchor as the center, mirroring the delta.
    public static RectD RectBounds(PointD anchor, PointD point, bool constrain, bool fromCenter)
    {
        double dx = point.X - anchor.X,
            dy = point.Y - anchor.Y;
        if (constrain)
        {
            double s = Math.Max(Math.Abs(dx), Math.Abs(dy));
            dx = dx < 0 ? -s : s;
            dy = dy < 0 ? -s : s;
        }
        if (fromCenter)
        {
            double hx = Math.Abs(dx),
                hy = Math.Abs(dy);
            return new RectD(anchor.X - hx, anchor.Y - hy, 2 * hx, 2 * hy);
        }
        double x0 = Math.Min(anchor.X, anchor.X + dx),
            y0 = Math.Min(anchor.Y, anchor.Y + dy);
        return new RectD(x0, y0, Math.Abs(dx), Math.Abs(dy));
    }

    // Line from anchor to the drag point. constrain snaps the direction to the nearest 45°; fromCenter
    // grows the line symmetrically about the anchor.
    public static LineGeometry BuildLine(
        PointD anchor,
        PointD point,
        bool constrain,
        bool fromCenter,
        ArrowheadSpec startCap,
        ArrowheadSpec endCap
    )
    {
        double dx = point.X - anchor.X,
            dy = point.Y - anchor.Y;
        if (constrain)
        {
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len > 0)
            {
                double snapped = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
                dx = len * Math.Cos(snapped);
                dy = len * Math.Sin(snapped);
            }
        }
        PointD start,
            end;
        if (fromCenter)
        {
            start = new PointD(anchor.X - dx, anchor.Y - dy);
            end = new PointD(anchor.X + dx, anchor.Y + dy);
        }
        else
        {
            start = anchor;
            end = new PointD(anchor.X + dx, anchor.Y + dy);
        }
        return new LineGeometry(start, end, startCap, endCap);
    }

    public static ShapeGeometry Build(
        ShapeKind kind,
        PointD anchor,
        PointD point,
        bool constrain,
        bool fromCenter,
        ArrowheadSpec startCap,
        ArrowheadSpec endCap,
        double cornerRadius = 0
    ) =>
        kind switch
        {
            ShapeKind.Rectangle => new RectangleGeometry(
                RectBounds(anchor, point, constrain, fromCenter),
                cornerRadius
            ),
            ShapeKind.Ellipse => new EllipseGeometry(
                RectBounds(anchor, point, constrain, fromCenter)
            ),
            ShapeKind.Line => BuildLine(anchor, point, constrain, fromCenter, startCap, endCap),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    // A zero-area rect/ellipse or a zero-length line commits nothing (the create command discards).
    public static bool IsDegenerate(ShapeGeometry g) =>
        g switch
        {
            RectangleGeometry r => r.Rect.Width < DegenerateEpsilon
                || r.Rect.Height < DegenerateEpsilon,
            EllipseGeometry e => e.Rect.Width < DegenerateEpsilon
                || e.Rect.Height < DegenerateEpsilon,
            LineGeometry l => Math.Abs(l.End.X - l.Start.X) < DegenerateEpsilon
                && Math.Abs(l.End.Y - l.Start.Y) < DegenerateEpsilon,
            _ => true,
        };
}

internal sealed class ShapeCreateSession : PinnedPreviewSession, IShapeCreateSession
{
    private readonly ShapeCreateDescriptor _descriptor;
    private readonly PointD _anchor;
    private PointD _latestPoint; // no drag yet ⇒ anchor ⇒ degenerate ⇒ commit discards
    private bool _constrain;
    private bool _fromCenter;

    internal ShapeCreateSession(Document doc, ShapeCreateDescriptor descriptor, PointD anchor)
        : base(doc, "shape")
    {
        _descriptor = descriptor;
        _anchor = anchor;
        _latestPoint = anchor;
    }

    public Task DragToAsync(
        PointD point,
        bool constrain,
        bool fromCenter,
        CancellationToken ct = default
    )
    {
        ShapeContent content;
        lock (Gate)
        {
            ThrowIfClosed();
            _latestPoint = point;
            _constrain = constrain;
            _fromCenter = fromCenter;
            content = BuildContent();
        }
        // The SAME command the commit runs. A degenerate geometry makes it a no-op that returns the
        // baseline, so publishing it clears any previous preview — which is exactly what shrinking a
        // drag back to nothing should look like, with no separate rule to keep in step.
        return PreviewAsync(NewCommand(content), ct);
    }

    public override void Update(in InteractiveInputValue input)
    {
        if (input.Point is { } p)
            _ = DragToAsync(p, constrain: false, fromCenter: false);
    }

    public override Task<CommandResult> CommitAsync(CancellationToken ct = default)
    {
        ShapeContent content;
        lock (Gate)
        {
            ThrowIfClosed();
            Terminated = true;
            content = BuildContent();
        }
        return Commit(NewCommand(content), ct);
    }

    private NewShapeLayerCommand NewCommand(ShapeContent content) =>
        new NewShapeLayerCommand(_descriptor.DisplayName, _descriptor.LayerName, content);

    private ShapeContent BuildContent()
    {
        var geometry = ShapeGeometryOps.Build(
            _descriptor.Kind,
            _anchor,
            _latestPoint,
            _constrain,
            _fromCenter,
            _descriptor.StartCap,
            _descriptor.EndCap,
            _descriptor.CornerRadius
        );
        return new ShapeContent(
            geometry,
            _descriptor.Fill,
            _descriptor.Stroke,
            Matrix3x2D.Identity
        );
    }

    // One committed gesture folds into one undo entry: build the ShapeLayer and insert it in a single Apply.
    // A degenerate drag (zero-area rect/ellipse, zero-length line) discards — the command returns the input
    // revision, a no-op that keeps history and refcounts intact (the empty-text precedent).
    private sealed class NewShapeLayerCommand(
        string undoName,
        string layerName,
        ShapeContent content
    ) : DocumentCommand
    {
        public override string DisplayName => undoName;

        protected internal override DocumentRevision Apply(CommandContext ctx)
        {
            if (ShapeGeometryOps.IsDegenerate(content.Geometry))
                return ctx.Revision;
            DocumentLimits.ValidateLayerCount(ctx.Revision.NodeCount + 1);
            var layer = new ShapeLayer(
                new LayerCommon(
                    ctx.NewLayerId(),
                    layerName,
                    true,
                    1f,
                    1f,
                    BlendMode.Normal,
                    LayerLocks.None,
                    false,
                    null,
                    LayerEffectStack.Empty,
                    ctx.NextContentVersion()
                ),
                content
            );
            ctx.MarkWholeCanvas();
            return ctx.With(
                root: TreeOps.Insert(ctx.Revision.Root, layer, LayerInsertion.AboveTop)
            );
        }
    }
}

internal sealed class ShapeEditSession : PinnedPreviewSession, IShapeEditSession
{
    private readonly LayerId _targetId;
    private ShapeContent _content;

    public ShapeContent Content
    {
        get
        {
            lock (Gate)
                return _content;
        }
    }

    internal ShapeEditSession(Document doc, LayerId id)
        : base(doc, "shape")
    {
        try
        {
            var node =
                PreSession.FindLayer(id)
                ?? throw new InvalidLayerOperationException(
                    LayerOperationError.UnknownLayer,
                    $"No layer {id.Value}"
                );
            var layer =
                node as ShapeLayer
                ?? throw new InvalidLayerOperationException(
                    LayerOperationError.NotAShape,
                    $"Layer {id.Value} is not a shape layer"
                );
            if ((layer.Locks & LayerLocks.Pixels) != 0)
                throw new LayerLockedException(
                    layer.Locks,
                    $"Layer {layer.Name} is locked for editing"
                );
            _targetId = id;
            _content = layer.Content;
        }
        catch
        {
            AbortConstruction();
            throw;
        }
    }

    public Task SetContentAsync(ShapeContent content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ShapeContent snapshot;
        lock (Gate)
        {
            ThrowIfClosed();
            _content = content;
            snapshot = _content;
        }
        return PreviewAsync(new SetShapeContentCommand(_targetId, snapshot), ct);
    }

    public Task SetCornerRadiusAsync(double radius, CancellationToken ct = default)
    {
        ShapeContent snapshot;
        lock (Gate)
        {
            ThrowIfClosed();
            if (_content.Geometry is not RectangleGeometry rect)
                throw new InvalidOperationException(
                    "corner radius applies only to rectangle shapes"
                );
            _content = _content with { Geometry = rect with { CornerRadius = radius } };
            snapshot = _content;
        }
        return PreviewAsync(new SetShapeContentCommand(_targetId, snapshot), ct);
    }

    public override void Update(in InteractiveInputValue input)
    {
        if (input.Parameters is ShapeContent content)
            _ = SetContentAsync(content);
    }

    public override Task<CommandResult> CommitAsync(CancellationToken ct = default)
    {
        ShapeContent content;
        lock (Gate)
        {
            ThrowIfClosed();
            Terminated = true;
            content = _content;
        }
        return Commit(new SetShapeContentCommand(_targetId, content), ct);
    }
}
