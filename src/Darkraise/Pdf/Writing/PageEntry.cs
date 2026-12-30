using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Writing;

/// <summary>A page of the file that is being written.</summary>
/// <param name="reference">Its object.</param>
/// <param name="shown">The part of the paper that is shown.</param>
/// <param name="rotation">How far it is turned.</param>
internal sealed class PageEntry(PdfReference reference, PdfRectangle shown, int rotation)
{
    internal PdfReference Reference => reference;

    internal int Rotation { get; private set; } = rotation;

    internal bool IsTurned { get; private set; }

    /// <summary>The page of a file that it was; null for a new one.</summary>
    internal PdfPage? Page { get; init; }

    /// <summary>What copies the page from another file; null when it is not from another.</summary>
    internal PageCopier? Copier { get; init; }

    /// <summary>Whether it is a second page like <see cref="Page"/>, which stays what it is.</summary>
    internal bool IsSecond { get; init; }

    /// <summary>Notes of this file that a copied page gets beside its own.</summary>
    internal List<PdfObject> Added { get; } = [];

    /// <summary>Notes that are taken off the page.</summary>
    internal HashSet<PdfDictionary> Removed { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>What was drawn on or made anew; null when nothing was.</summary>
    internal PdfDictionary? Dictionary { get; set; }

    /// <summary>From points from its upper left corner, as it is shown at last, to its own coordinates.</summary>
    internal Matrix3x2D ToPage => PdfPage.GetView(shown, Rotation).Invert();

    internal void Turn(int degrees)
    {
        Rotation = (((Rotation + (degrees % 360)) % 360) + 360) % 360;
        IsTurned = true;
    }

    /// <summary>A page's entries, with what it takes from the nodes around it, which it has no more elsewhere.</summary>
    internal static PdfDictionary GetWhole(PdfDictionary page, PdfPage from) =>
        page.With(
            ("Type", Values.Name("Page")),
            ("Resources", page.GetDictionary("Resources") is null ? from.Resources : page.GetWritten("Resources")),
            ("MediaBox", ToArray(from.MediaBox)),
            ("CropBox", from.CropBox == from.MediaBox ? null : ToArray(from.CropBox)),
            ("Rotate", from.Rotation == 0 ? null : Values.Integer(from.Rotation))
        );

    /// <summary>The contents of a page with something drawn over or beneath what it has.</summary>
    internal static PdfArray AddContent(PdfFileWriter file, PdfDictionary page, ReadOnlyMemory<byte> content, bool isBeneath)
    {
        var drawn = new SyntaxWriter();
        drawn.Raw(isBeneath ? "q\n" : "\nQ q\n").Raw(content.Span).Operator("Q");
        PdfReference own = file.AddStream(PdfDictionary.Empty, drawn.Written);
        PdfObject[] before =
            page["Contents"] is PdfArray several ? [.. several.Items]
            : page.GetWritten("Contents") is { } one and not PdfNull ? [one]
            : [];
        // What the page changes, it changes for itself.
        return isBeneath
            ? Values.Array([own, .. before])
            : Values.Array([file.AddStream(PdfDictionary.Empty, "q\n"u8.ToArray()), .. before, own]);
    }

    private static PdfArray ToArray(PdfRectangle box) => Values.Numbers(box.Left, box.Bottom, box.Right, box.Top);
}
