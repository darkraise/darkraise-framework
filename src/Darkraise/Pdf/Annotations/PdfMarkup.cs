using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Writing;

namespace Darkraise.Pdf.Annotations;

/// <summary>A note or a mark that <see cref="PdfPageWriter.AddAnnotation"/> puts on a page.</summary>
public sealed record PdfMarkup
{
    /// <summary>
    /// What it is: <see cref="PdfAnnotationKind.Text"/>, a mark on text, <see cref="PdfAnnotationKind.Square"/>,
    /// <see cref="PdfAnnotationKind.Circle"/>, <see cref="PdfAnnotationKind.Ink"/>, or
    /// <see cref="PdfAnnotationKind.Stamp"/> and <see cref="PdfAnnotationKind.FreeText"/>, which need <see cref="Draw"/>.
    /// </summary>
    public required PdfAnnotationKind Kind { get; init; }

    /// <summary>
    /// Where it is, in the coordinates that are drawn in: a rectangle for each line of text that is marked, and one for
    /// anything else. One without a size is made as large as the symbol of a text.
    /// </summary>
    public IReadOnlyList<RectD> Areas { get; init; } = [];

    /// <summary>The strokes of ink, each a row of points.</summary>
    public IReadOnlyList<IReadOnlyList<PointD>> Strokes { get; init; } = [];

    /// <summary>What it says; empty for nothing.</summary>
    public string Text { get; init; } = "";

    /// <summary>Who wrote it; null to leave it out.</summary>
    public string? Author { get; init; }

    /// <summary>What it is about; null to leave it out.</summary>
    public string? Subject { get; init; }

    /// <summary>When it was written; null to leave it out.</summary>
    public DateTimeOffset? Time { get; init; }

    /// <summary>Its colour; null for a usual one of its kind.</summary>
    public ColorRgba? Color { get; init; }

    /// <summary>How much of it covers what lies under it.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from 0 to 1.</exception>
    public double Opacity
    {
        get;
        init =>
            field = value is >= 0 and <= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "From 0 to 1.");
    } = 1;

    /// <summary>How wide its lines are.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from 0 to 1000.</exception>
    public double LineWidth
    {
        get;
        init =>
            field = value is >= 0 and <= 1000
                ? value
                : throw new ArgumentOutOfRangeException(nameof(value), value, "From 0 to 1000.");
    } = 1;

    /// <summary>Draws how it looks, on a page of the size of its area; null for the usual look of its kind.</summary>
    public Action<PdfPageWriter>? Draw { get; init; }
}
