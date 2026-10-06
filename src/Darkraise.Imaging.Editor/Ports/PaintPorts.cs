using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// One stroke's configuration, in the app's own terms. Names engine primitives only — never Document
/// — so a tool controller and its tests can build one.
/// </summary>
public sealed record StrokeSpec
{
    public required BrushToolKind Tool { get; init; }
    public required BrushParameters Brush { get; init; }

    /// <summary>
    /// The layer the stroke writes. Null only for <see cref="PaintTargetKind.SelectionMask"/>: the Quick
    /// Mask is document state and belongs to no layer (doc 05 §Targets).
    /// </summary>
    public required LayerId? TargetLayer { get; init; }

    /// <summary>
    /// Which of the layer's two editable surfaces this stroke writes. Defaults to LayerPixels, so every
    /// construction that predates masks — the brush controller, the eyedropper tests, the tool-rail
    /// tests — keeps meaning exactly what it meant. PaintTargetKind is an engine enum, not a Document,
    /// so it is legal on a port type (port canon H2-01).
    /// </summary>
    public PaintTargetKind Target { get; init; } = PaintTargetKind.LayerPixels;
    public ColorRgba Foreground { get; init; }
    public ColorRgba Background { get; init; }

    /// <summary>
    /// Required when <see cref="Tool"/> is <c>CloneStamp</c> or <c>HealingBrush</c>, ignored otherwise. Named CloneOptions
    /// rather than Clone because records disallow a member called Clone (CS8859 - it collides with the
    /// synthesized copy `with` uses), which the engine's own descriptor hit first and records in place.
    ///
    /// <para>
    /// The SAME instance is expected to arrive on every stroke of one clone gesture: the engine caches
    /// aligned mode's resolved offset on it, and has no other place to keep state that must outlive a
    /// single stroke. <see cref="Tools.CloneToolController"/> owns that lifetime.
    /// </para>
    /// </summary>
    public CloneOptions? CloneOptions { get; init; }
}

/// <summary>
/// The outcome of asking for a stroke: exactly one of <see cref="Handle"/> and
/// <see cref="RefusalReason"/> is non-null. A refusal rather than an exception because the engine
/// throws on a locked or non-raster target, and clicking with a group layer selected is a routine
/// user situation the status bar answers — not an exceptional one.
/// </summary>
public readonly record struct StrokeStart
{
    private StrokeStart(IStrokeHandle? handle, string? refusalReason)
    {
        Handle = handle;
        RefusalReason = refusalReason;
    }

    public IStrokeHandle? Handle { get; }
    public string? RefusalReason { get; }

    public static StrokeStart Started(IStrokeHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        return new StrokeStart(handle, null);
    }

    public static StrokeStart Refused(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new StrokeStart(null, reason);
    }
}

/// <summary>A stroke in progress. Disposing without committing cancels.</summary>
public interface IStrokeHandle : IDisposable
{
    void Extend(PointD documentPoint);
    Task CommitAsync(CancellationToken ct = default);
    void Cancel();
}

/// <summary>
/// The shell's paint path into a document. <see cref="SampleColor"/> lives here rather than on its own
/// port because it reads the same composited document and would otherwise need a second adapter over
/// the same surface for one method.
/// </summary>
public interface IDocumentPaintPort
{
    StrokeStart BeginStroke(StrokeSpec spec);

    /// <summary>The composited colour at a document point, or null when the point is off-canvas.</summary>
    ColorRgba? SampleColor(PointD documentPoint);
}
