using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Vector;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// One live shape-creation gesture. Every drag step is asynchronous because it publishes a volatile
/// revision on the document's writer lane — the preview a person actually sees, rather than the
/// self-rasterized one the engine used to throw away.
/// </summary>
public interface IShapeCreateHandle : IAsyncDisposable
{
    /// <param name="constrain">Shift: square for a rectangle or ellipse, nearest 45° for a line.</param>
    /// <param name="fromCentre">Alt: grow about the anchor rather than away from it.</param>
    /// <param name="point">The pointer's current position, in document pixels.</param>
    /// <param name="ct">Cancels the drag step.</param>
    Task DragToAsync(PointD point, bool constrain, bool fromCentre, CancellationToken ct = default);

    /// <summary>
    /// One undo step. A degenerate drag — a click with no movement — commits nothing and leaves no
    /// entry, which is the engine command's own no-op path rather than a rule this layer repeats.
    /// </summary>
    Task<CommandResult> CommitAsync(CancellationToken ct = default);

    void Cancel();
}

/// <summary>One live edit of an existing shape layer.</summary>
public interface IShapeEditHandle : IAsyncDisposable
{
    /// <summary>The layer's content as it stands, so an options strip can show what is on the picture.</summary>
    ShapeContent Content { get; }

    Task SetContentAsync(ShapeContent content, CancellationToken ct = default);
    Task SetCornerRadiusAsync(double radius, CancellationToken ct = default);
    Task<CommandResult> CommitAsync(CancellationToken ct = default);
    void Cancel();
}

/// <summary>
/// Why re-entry has a refusal shape and creation does not: only re-entry names a layer, and that layer
/// may be missing, not a shape, or locked. Mirrors <c>TextEditStart</c> for the same reason.
/// </summary>
public sealed record ShapeEditStart(IShapeEditHandle? Handle, ShapeEditRefusal Refusal)
{
    public static ShapeEditStart Started(IShapeEditHandle handle) => new(handle, ShapeEditRefusal.None);

    public static ShapeEditStart Refused(ShapeEditRefusal refusal) => new(null, refusal);
}

public enum ShapeEditRefusal : byte
{
    None,
    UnknownLayer,
    NotAShape,
    Locked,
}

/// <summary>
/// The shell's shape create/edit path into a document (FR-TXT-06/07, FR-DOC-11). Names engine
/// primitives and the vector model only — never <c>Document</c> — per the H2-01 port canon.
///
/// <para>Session-scoped, and sharing the document's single interactive slot with paint, transform,
/// text and the layer-opacity scrub: the engine allows one live gesture per document, so a shape drag
/// and a brush stroke cannot overlap.</para>
/// </summary>
public interface IDocumentShapePort
{
    IShapeCreateHandle BeginCreate(ShapeCreateDescriptor descriptor, PointD anchor);

    ShapeEditStart BeginEdit(LayerId layer);
}
