using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Filters;

/// <summary>Undoes the filters of a stream, one after another.</summary>
/// <remarks>Damaged data is kept as far as it can be read, as every viewer does.</remarks>
internal static class StreamDecoder
{
    private const int MaxFilters = 32;

    internal static PdfStreamData Decode(
        byte[] raw,
        PdfDictionary dictionary,
        PdfWork work,
        long maxBytes,
        CancellationToken cancellationToken
    )
    {
        PdfObject filters = dictionary["Filter"],
            parameters = dictionary["DecodeParms"];
        int count = filters switch
        {
            PdfName => 1,
            PdfArray array => array.Count,
            _ => 0,
        };
        if (count > MaxFilters)
            throw new LimitExceededException($"A stream of the PDF file has more than {MaxFilters} filters.");
        ReadOnlyMemory<byte> bytes = raw;
        bool isComplete = true;
        for (int i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? name = ((filters as PdfArray)?[i] ?? filters) is PdfName filter ? filter.Value : null;
            PdfDictionary own =
                ((parameters as PdfArray)?[i] ?? (i == 0 ? parameters : null)) as PdfDictionary ?? PdfDictionary.Empty;
            PdfPictureFilter? picture = name switch
            {
                "CCITTFaxDecode" or "CCF" => PdfPictureFilter.CcittFax,
                "JBIG2Decode" => PdfPictureFilter.Jbig2,
                "DCTDecode" or "DCT" => PdfPictureFilter.Jpeg,
                "JPXDecode" => PdfPictureFilter.Jpeg2000,
                _ => null,
            };
            if (picture is not null)
                return new PdfStreamData(bytes, picture, own, isComplete && i == count - 1);

            var output = new FilterOutput(work, maxBytes, cancellationToken);
            switch (name)
            {
                case "FlateDecode" or "Fl":
                    isComplete &= FlateFilter.Decode(bytes, output);
                    break;
                case "LZWDecode" or "LZW":
                    isComplete &= LzwFilter.Decode(bytes.Span, own.GetInt32("EarlyChange", 1), output);
                    break;
                case "ASCIIHexDecode" or "AHx":
                    TextFilters.DecodeHex(bytes.Span, output);
                    break;
                case "ASCII85Decode" or "A85":
                    TextFilters.DecodeBase85(bytes.Span, output);
                    break;
                case "RunLengthDecode" or "RL":
                    TextFilters.DecodeRunLength(bytes.Span, output);
                    break;
                // The security handler has seen to it.
                case "Crypt":
                    continue;
                default:
                    throw new UnsupportedFormatException($"A stream of the PDF file has the unknown filter {name}.");
            }

            bytes = output.ToMemory();
            if (name is "FlateDecode" or "Fl" or "LZWDecode" or "LZW")
                bytes = Predictor.Undo(bytes, own, work);
        }

        return new PdfStreamData(bytes, null, PdfDictionary.Empty, isComplete);
    }
}
