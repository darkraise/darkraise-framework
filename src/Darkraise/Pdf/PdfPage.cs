using Darkraise.Imaging;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf;

/// <summary>A page of a PDF file.</summary>
public sealed class PdfPage
{
    internal PdfPage(int index, PdfDictionary dictionary, PageAttributes attributes)
    {
        Index = index;
        Dictionary = dictionary;
        Resources = attributes.Resources;
        // The size of US Letter, which PDFium takes too.
        MediaBox = attributes.MediaBox is { IsEmpty: false } media ? media : new PdfRectangle(0, 0, 612, 792);
        CropBox = attributes.CropBox?.Intersect(MediaBox) is { IsEmpty: false } crop ? crop : MediaBox;
        Rotation = attributes.Rotation;
    }

    /// <summary>Its place in the document, from 0.</summary>
    public int Index { get; }

    /// <summary>The paper.</summary>
    public PdfRectangle MediaBox { get; }

    /// <summary>The part of the paper that is shown, which is all of it unless the page says otherwise.</summary>
    public PdfRectangle CropBox { get; }

    /// <summary>How far the page is turned clockwise when it is shown: 0, 90, 180 or 270 degrees.</summary>
    public int Rotation { get; }

    internal PdfDictionary Dictionary { get; }

    internal PdfDictionary Resources { get; }
}

/// <summary>What a page takes from the nodes of the page tree around it, unless it has its own.</summary>
internal readonly record struct PageAttributes(
    PdfDictionary Resources,
    PdfRectangle? MediaBox,
    PdfRectangle? CropBox,
    int Rotation
)
{
    internal PageAttributes With(PdfDictionary node) =>
        new(
            node.GetDictionary("Resources") ?? Resources,
            PdfRectangle.Read(node.GetArray("MediaBox")) ?? MediaBox,
            PdfRectangle.Read(node.GetArray("CropBox")) ?? CropBox,
            // Turns that are not by quarters are no turns.
            node["Rotate"] is PdfNumber turn
                ? ((turn.ToInt32() / 90 % 4) + 4) % 4 * 90
                : Rotation
        );
}
