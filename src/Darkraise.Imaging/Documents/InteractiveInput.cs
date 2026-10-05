using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Documents;

public enum InteractiveCoalescing
{
    LatestWins,
    PointQueue,
}

public readonly record struct InteractiveDescriptor(
    string DisplayName,
    InteractiveCoalescing Coalescing
);

public readonly struct InteractiveInputValue
{
    public PointD? Point { get; init; }
    public float Pressure { get; init; }
    public object? Parameters { get; init; }

    // Ordered-queue stroke payload (doc 05 §Stroke pipeline). A nullable struct, not boxed through
    // Parameters, so posting a point on the pointer hot path allocates nothing.
    public StrokePoint? Stroke { get; init; }

    // Latest-wins Move delta (doc 08 §Move tool). Same no-boxing nullable-struct idiom as Stroke.
    public PointI? MoveDelta { get; init; }

    // Latest-wins Free-Transform affine (doc 08 §Free Transform pipeline). Same no-boxing nullable-struct
    // idiom: posting a handle-drag or numeric-entry matrix on the UI hot path allocates nothing.
    public Matrix3x2D? AffineMatrix { get; init; }

    // Latest-wins Distort/Perspective destination corners (doc 08 §Distort & Perspective, X9). QuadD is a
    // record struct, so the same no-boxing nullable-struct idiom carries a four-corner handle drag with no
    // allocation. The session solves the 4-point homography (source content quad → these corners) on Update.
    public QuadD? HomographyCorners { get; init; }
}

// Canonical input idiom (doc 00): value struct built via the static factory; docs 05/08 add members.
public static class InteractiveInput
{
    [SuppressMessage(
        "Naming",
        "CA1720:Identifier contains type name",
        Justification = "Pointer names a pointing input device (mouse/pen/touch), per the doc 00/05/08 "
            + "public API sketch — not the native pointer type CA1720 guards against."
    )]
    public static InteractiveInputValue Pointer(PointD point, float pressure = 1f) =>
        new() { Point = point, Pressure = pressure };

    public static InteractiveInputValue Parameters(object parameters) =>
        new() { Parameters = parameters };

    public static InteractiveInputValue Stroke(in StrokePoint point) => new() { Stroke = point };

    public static InteractiveInputValue MoveDelta(PointI delta) => new() { MoveDelta = delta };

    public static InteractiveInputValue AffineMatrix(in Matrix3x2D matrix) =>
        new() { AffineMatrix = matrix };

    public static InteractiveInputValue HomographyCorners(in QuadD corners) =>
        new() { HomographyCorners = corners };
}

public sealed class InteractiveContext
{
    private readonly TileStore _store;

    internal InteractiveContext(TileStore store, DocumentRevision revision)
    {
        _store = store;
        Revision = revision;
    }

    public DocumentRevision Revision { get; internal set; }

    public SurfaceWriter OpenWriter(TileSurface source) => new(source, _store);

    internal RectI PreviewDirty { get; private set; }

    public void PublishPreview(TileSurface content, RectI dirty) =>
        PreviewDirty = RectI.Union(PreviewDirty, dirty);
}

public interface IInteractiveHandler
{
    void OnUpdate(in InteractiveInputValue input, InteractiveContext ctx); // build the interactive preview
    TileSurface Commit(CommandContext ctx, out TileDeltaSet delta); // fold into one revision
}

public interface IInteractiveSession : IDisposable
{
    void Update(in InteractiveInputValue input); // non-blocking; UI-thread safe
    Task<CommandResult> CommitAsync(CancellationToken ct = default);
    void Cancel();
}
