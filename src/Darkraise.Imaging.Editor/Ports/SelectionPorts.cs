using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// One selection geometry in document coordinates, in the app's own terms. Mirrors the engine's
/// SelectionShape trio (Selections/ShapeRasterizer.cs) without a controller having to construct engine
/// records at a call site; <see cref="DocumentSelectionPort"/> is the single place the two meet.
/// </summary>
public sealed record SelectionShapeSpec
{
    private SelectionShapeSpec() { }

    public RectD? Rect { get; private init; }

    /// <summary>The corner radius of <see cref="Rect"/>, in document pixels; zero for square corners.</summary>
    public double CornerRadius { get; private init; }
    public RectD? EllipseBounds { get; private init; }
    public ImmutableArray<PointD> Points { get; private init; } = [];

    public static SelectionShapeSpec Rectangle(RectD rect) => new() { Rect = rect };

    public static SelectionShapeSpec RoundedRectangle(RectD rect, double radius) => new() { Rect = rect, CornerRadius = radius };

    public static SelectionShapeSpec Ellipse(RectD bounds) => new() { EllipseBounds = bounds };

    /// <summary>
    /// Three points is the least that encloses any area, and it is what PolygonShape's own degeneracy
    /// guard requires (SetSelectionShapeCommand.IsDegenerate). Two or fewer is a mis-gesture — a lasso
    /// click with no drag — which the controller drops before reaching a document; throwing here catches
    /// a caller that did not.
    /// </summary>
    public static SelectionShapeSpec Polygon(ImmutableArray<PointD> points)
    {
        if (points.IsDefaultOrEmpty || points.Length < 3)
            throw new ArgumentException("A polygon selection needs at least three points.", nameof(points));
        return new SelectionShapeSpec { Points = points };
    }
}

/// <summary>
/// Magic-wand parameters. <see cref="TargetLayer"/> is required unless <see cref="SampleAllLayers"/> is
/// set, because WandSelectCommand's own constructor rejects that combination.
/// </summary>
public sealed record WandSpec
{
    public required int Tolerance { get; init; }
    public bool Contiguous { get; init; } = true;
    public bool SampleAllLayers { get; init; }
    public LayerId? TargetLayer { get; init; }
}

/// <summary>
/// The outcome of a selection operation: a refusal rather than an exception, because
/// InvalidSelectionOperationException is thrown for routine user situations — Reselect with nothing
/// stored — which the status bar answers. Mirrors <see cref="StrokeStart"/>'s shape.
/// </summary>
public readonly record struct SelectionResult
{
    private SelectionResult(bool applied, string? refusalReason)
    {
        Applied = applied;
        RefusalReason = refusalReason;
    }

    public bool Applied { get; }
    public string? RefusalReason { get; }

    public static SelectionResult Ok() => new(true, null);

    public static SelectionResult Refused(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new SelectionResult(false, reason);
    }
}

/// <summary>
/// The shell's selection path into a document. Beside <see cref="IDocumentPaintPort"/> rather than
/// folded into it: a selection is not a layer edit and not a stroke, and per the H2-01 port canon a
/// controller signature may never name Document.
///
/// <para>
/// Asynchronous, unlike <see cref="IDocumentPaintPort.BeginStroke"/>, because a selection refusal is
/// only knowable asynchronously. Every operation here is a DocumentCommand, and a command's validation
/// lives in its Apply — ReselectCommand throws InvalidSelectionOperationException from inside Apply,
/// which runs on the engine's write queue — so Document.ExecuteAsync returns a FAULTED TASK rather than
/// throwing at the call. A synchronous signature could only ever report "accepted", which would make
/// "Nothing to reselect." unreachable. BeginStroke can be synchronous precisely because
/// BrushStrokeHandler.Create validates before the session starts, on the caller's thread.
/// </para>
/// </summary>
public interface IDocumentSelectionPort
{
    Task<SelectionResult> SetShapeAsync(SelectionShapeSpec shape, SelectionCombineMode mode);

    Task<SelectionResult> WandAsync(PointD documentPoint, WandSpec spec, SelectionCombineMode mode);

    Task<SelectionResult> SelectAllAsync();

    Task<SelectionResult> DeselectAsync();

    Task<SelectionResult> ReselectAsync();

    Task<SelectionResult> InvertAsync();

    bool HasSelection { get; }

    /// <summary>Tight bounds of the active selection, or null when nothing is selected.</summary>
    RectI? SelectionBounds { get; }

    /// <summary>Whether the document is in Quick Mask (FR-SEL-08).</summary>
    bool IsQuickMask { get; }

    Task<SelectionResult> EnterQuickMaskAsync(ColorRgba overlayColor, float overlayOpacity);

    Task<SelectionResult> ExitQuickMaskAsync();
}
