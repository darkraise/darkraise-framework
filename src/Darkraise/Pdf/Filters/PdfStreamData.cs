using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Filters;

/// <summary>The data of a stream.</summary>
/// <param name="Bytes">The bytes, unpacked as far as that makes no picture.</param>
/// <param name="Picture">The filter that makes a picture of the bytes; null when they are the data itself.</param>
/// <param name="Parameters">The parameters of that filter.</param>
/// <param name="IsComplete">Whether nothing was left out because it was damaged.</param>
internal readonly record struct PdfStreamData(
    ReadOnlyMemory<byte> Bytes,
    PdfPictureFilter? Picture,
    PdfDictionary Parameters,
    bool IsComplete
);

internal enum PdfPictureFilter
{
    CcittFax,
    Jbig2,
    Jpeg,
    Jpeg2000,
}
