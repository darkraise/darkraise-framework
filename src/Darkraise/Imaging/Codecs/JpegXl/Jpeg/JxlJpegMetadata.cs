// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/decode_to_jpeg.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Jpeg;

// JxlToJpegDecoder's metadata: the Exif and XMP segments a jbrd box describes take their payload from the container's
// first Exif and xml boxes (inflated from brob), whose sizes must match. An Exif box's first 4 bytes (the TIFF header
// offset) are not part of the segment.
internal static class JxlJpegMetadata
{
    // The size of the Exif box the box's Exif segment needs, or null when it has none.
    public static int? ExifBoxSize(JxlJpegData jpeg) =>
        Single(jpeg, JxlAppMarkerType.Exif, "Exif") is { } i ? (int)jpeg.AppSizes[i] + 4 - 9 : null;

    // The size of the xml box the box's XMP segment needs, or null when it has none.
    public static int? XmpBoxSize(JxlJpegData jpeg) =>
        Single(jpeg, JxlAppMarkerType.Xmp, "XMP") is { } i ? (int)jpeg.AppSizes[i] - 32 : null;

    // SetExif.
    public static void SetExif(JxlJpegData jpeg, ReadOnlySpan<byte> box)
    {
        byte[] segment = jpeg.AppData[Single(jpeg, JxlAppMarkerType.Exif, "Exif")!.Value];
        if (segment.Length != box.Length + 9 - 4)
        {
            throw Mismatch("Exif", segment.Length, box.Length);
        }

        box[4..].CopyTo(segment.AsSpan(9));
    }

    // SetXmp.
    public static void SetXmp(JxlJpegData jpeg, ReadOnlySpan<byte> box)
    {
        byte[] segment = jpeg.AppData[Single(jpeg, JxlAppMarkerType.Xmp, "XMP")!.Value];
        if (segment.Length != box.Length + 32)
        {
            throw Mismatch("xml", segment.Length, box.Length);
        }

        box.CopyTo(segment.AsSpan(32));
    }

    // NumExifMarkers and NumXmpMarkers: at most one segment of the kind, as one box holds it.
    private static int? Single(JxlJpegData jpeg, JxlAppMarkerType type, string name)
    {
        int? found = null;
        for (int i = 0; i < jpeg.AppMarkerTypes.Length; i++)
        {
            if (jpeg.AppMarkerTypes[i] != type)
            {
                continue;
            }

            if (found is not null)
            {
                throw new MalformedFileException($"The JPEG XL jbrd box has more than one {name} segment.");
            }

            found = i;
        }

        return found;
    }

    private static MalformedFileException Mismatch(string box, int segment, int size) =>
        new($"The JPEG XL {box} box holds {size} bytes, which do not fill the jbrd box's {segment}-byte segment.");
}
