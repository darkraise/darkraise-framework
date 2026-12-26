using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Writing;

/// <summary>A picture that a <see cref="PdfWriter"/> holds, for any number of its pages to show.</summary>
public sealed class PdfPicture
{
    internal PdfPicture(PdfWriter writer, PdfReference reference, int width, int height)
    {
        (Writer, Reference, Width, Height) = (writer, reference, width, height);
    }

    /// <summary>How many pixels it is wide.</summary>
    public int Width { get; }

    /// <summary>How many pixels it is high.</summary>
    public int Height { get; }

    internal PdfWriter Writer { get; }

    internal PdfReference Reference { get; }
}
