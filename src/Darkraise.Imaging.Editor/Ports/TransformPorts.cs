using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>One move gesture's configuration, in the app's own terms.</summary>
public sealed record MoveSpec
{
    public required LayerId Target { get; init; }

    /// <summary>Alt-drag: the gesture becomes one "Duplicate &amp; Move" history entry (FR-XFRM-09).</summary>
    public bool DuplicateFirst { get; init; }

    /// <summary>Lift the active selection's pixels off the layer and move those instead of the layer.</summary>
    public bool FloatSelectionContents { get; init; }
}

/// <summary>One free-transform gesture's configuration (FR-XFRM-05, FR-XFRM-06).</summary>
public sealed record TransformSpec
{
    public required LayerId Target { get; init; }

    /// <summary>Transform the active selection's pixels rather than the whole layer.</summary>
    public bool SelectionPixels { get; init; }

    /// <summary>Start as a Distort or Perspective gesture, driven by corners from the first drag.</summary>
    public bool StartAsPerspective { get; init; }

    /// <summary>The pyramid level the canvas is drawing at, so the engine can warm the target there.</summary>
    public int PreviewLevel { get; init; }
}

/// <summary>
/// The outcome of asking for a move or a transform: exactly one of <see cref="Handle"/> and
/// <see cref="RefusalReason"/> is non-null. Deliberately the same shape as <see cref="StrokeStart"/>, so
/// a reader who knows the paint port knows this one.
/// </summary>
public readonly record struct GestureStart
{
    private GestureStart(IGestureHandle? handle, string? refusalReason, bool supportsPerspective)
    {
        Handle = handle;
        RefusalReason = refusalReason;
        SupportsPerspective = supportsPerspective;
    }

    public IGestureHandle? Handle { get; }
    public string? RefusalReason { get; }

    /// <summary>Transform only: whether corners may drive this gesture (Distort, Perspective).</summary>
    public bool SupportsPerspective { get; }

    public static GestureStart Started(IGestureHandle handle, bool supportsPerspective = false)
    {
        ArgumentNullException.ThrowIfNull(handle);
        return new GestureStart(handle, null, supportsPerspective);
    }

    public static GestureStart Refused(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new GestureStart(null, reason, false);
    }
}

/// <summary>
/// A move or transform in progress. Disposing without committing cancels, exactly as
/// <see cref="IStrokeHandle"/> does.
/// </summary>
public interface IGestureHandle : IDisposable
{
    /// <summary>Move only: the total offset from the gesture's start, in document pixels.</summary>
    void UpdateDelta(PointI delta);

    /// <summary>Transform only: the total matrix from the gesture's start.</summary>
    void UpdateMatrix(in Matrix3x2D matrix);

    /// <summary>
    /// Transform only: the four destination corners of the source bounds, clockwise from top-left. The first
    /// call on a Free Transform turns it into a perspective gesture for good.
    /// </summary>
    void UpdateCorners(in QuadD corners);

    /// <summary>
    /// Ends the gesture as one history step. A refusal comes back as <see cref="CommandResult.Failure"/>,
    /// with the picture already back where it was before the gesture, so the caller must say why.
    /// </summary>
    Task<CommandResult> CommitAsync(CancellationToken ct = default);

    void Cancel();
}

/// <summary>
/// The shell's move and free-transform path into a document. Synchronous like
/// <see cref="IDocumentPaintPort.BeginStroke"/> and unlike <see cref="IDocumentSelectionPort"/>, because
/// both MoveHandler.Create and TransformHandler.Create validate on the caller's thread before any
/// session starts — so a refusal is knowable at the call.
/// </summary>
public interface IDocumentTransformPort
{
    GestureStart BeginMove(MoveSpec spec);

    GestureStart BeginTransform(TransformSpec spec);

    /// <summary>Whether a Distort or Perspective gesture could start on this spec's target now.</summary>
    bool SupportsPerspective(TransformSpec spec);

    /// <summary>
    /// The document-space bounds a transform gesture would act on — the layer's, or the selection's when
    /// <see cref="TransformSpec.SelectionPixels"/> is set — so the shell can place its handles before the
    /// first Update. Null when there is nothing to transform.
    /// </summary>
    RectD? TransformSourceBounds(TransformSpec spec);

    /// <summary>
    /// The topmost layer whose pixels are opaque at <paramref name="documentPoint"/> (FR-XFRM-09's
    /// Move-tool auto-select), or null when nothing there meets that bar. The engine's LayerHitTest takes
    /// a DocumentRevision, which app tests cannot construct, so the adapter resolves it and this port
    /// names only a point, at LayerHitTest's own default alpha threshold.
    /// </summary>
    LayerId? HitTestTopmost(PointD documentPoint);
}
