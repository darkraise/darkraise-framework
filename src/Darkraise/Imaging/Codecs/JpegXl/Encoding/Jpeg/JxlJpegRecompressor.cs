// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/jpeg/enc_jpeg_data.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Jpeg;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Jpeg;

// What the headers and the boxes of the JPEG XL file take from a JPEG. IccProfile is null when the JPEG has none or its
// segments do not form one, and the colour is then sRGB. Exif is the TIFF data after the segment's "Exif\0\0" and Xmp the
// packet after its namespace, each of the first such segment, or null; the jbrd box refers to those bytes, so the boxes
// hold them unchanged. Orientation is the Exif one, 1 to 8.
internal sealed record JxlJpegFacts(
    byte[]? IccProfile,
    byte[]? Exif,
    byte[]? Xmp,
    int Orientation,
    JxlColorTransform ColorTransform,
    JxlChromaSubsampling Subsampling
);

// A JPEG taken apart for recompression, and what carries it in a JPEG XL file.
internal static class JxlJpegRecompressor
{
    // Reads a baseline or progressive Huffman JPEG whole. False with a reason when it is a valid JPEG that JPEG XL cannot
    // carry back byte for byte: arithmetic or lossless coding, 12 bits, 2 or 4 components, or a sampling factor above 2
    // or one that leaves a component between others. A malformed file throws MalformedFileException. A frame, a scan
    // count (MaxScans) or kept marker and tail data (MaxMetadataBytes) over limits throws ImageLimitExceededException
    // before its memory is allocated; the caller has checked the file's own length. MaxDecompressedBytes bounds what the
    // whole recompression holds, and what the way back is charged, so nothing after this call needs a budget.
    public static bool TryRead(
        ReadOnlyMemory<byte> jpeg,
        DecodeLimits limits,
        out JxlJpegData? data,
        out string? reason,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(limits);
        reason = JxlJpegParser.Read(jpeg, limits, out var read, cancellationToken);
        if (reason is null && IsSubsampledRgb(read))
        {
            reason = "it is RGB with subsampled components";
        }

        data = reason is null ? read : null;
        return data is not null;
    }

    public static JxlJpegFacts Describe(JxlJpegData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        byte[]? exif = JxlJpegSegments.Exif(data);
        return new JxlJpegFacts(
            JxlJpegSegments.Profile(data),
            exif,
            JxlJpegSegments.Xmp(data),
            exif is null ? 1 : ExifOrientation.Read(exif),
            ColorTransform(data),
            Subsampling(data)
        );
    }

    // The jbrd box's payload: what the coefficients do not hold of the file.
    public static byte[] WriteReconstructionData(JxlJpegData data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        return JxlJpegDataFields.Write(data, cancellationToken);
    }

    // The frame that holds the coefficients exactly: 8x8 transforms, the JPEG's quantisation tables, a correlation map
    // where the sampling allows one, no filter. The header has the colour transform and the subsampling of Describe. The
    // coefficients move: data has none afterwards.
    public static JxlVarDctState CreateState(
        JxlJpegData data,
        JxlFrameHeader header,
        JxlFrameDimensions dimensions,
        JxlEncoderParameters parameters,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(parameters);
        if (parameters.Kind != JxlFrameKind.Jpeg)
        {
            throw new ArgumentException("The parameters are not those of a recompressed JPEG.", nameof(parameters));
        }

        return JxlJpegFrame.Create(data, new JxlVarDctState(header, dimensions), cancellationToken);
    }

    private static bool IsSubsampledRgb(JxlJpegData data) =>
        ColorTransform(data) == JxlColorTransform.None
        && Array.Exists(data.Components, component => component.HSampFactor != 1 || component.VSampFactor != 1);

    // The colours a JPEG decoder shows (JpegColorSpaceRules) from the segments before the first scan: a JFIF one means
    // YCbCr, else the last Adobe one states the transform, else the component ids R, G and B mean none.
    // SetColorTransformFromJpegData takes any APP0 for JFIF and an Adobe segment of one length alone, wherever they are.
    private static JxlColorTransform ColorTransform(JxlJpegData data)
    {
        var components = data.Components;
        int count = data.MarkerOrder.TakeWhile(marker => marker != 0xDA).Count(marker => marker is >= 0xE0 and <= 0xEF);
        byte[][] segments = data.AppData[..count];
        if (components.Length != 3 || Array.Exists(segments, JxlJpegSegments.IsJfif))
        {
            return JxlColorTransform.YCbCr;
        }

        byte[]? adobe = Array.FindLast(segments, JxlJpegSegments.IsAdobe);
        bool rgb = adobe is not null
            ? adobe[14] == 0
            : components[0].Id == 'R' && components[1].Id == 'G' && components[2].Id == 'B';
        return rgb ? JxlColorTransform.None : JxlColorTransform.YCbCr;
    }

    // SetChromaSubsamplingFromJpegData: the frame's channels are Cb, Y, Cr, and a gray JPEG's are all its one component.
    private static JxlChromaSubsampling Subsampling(JxlJpegData data)
    {
        var components = data.Components;
        return components.Length == 1
            ? new JxlChromaSubsampling([Mode(components[0]), Mode(components[0]), Mode(components[0])])
            : new JxlChromaSubsampling([Mode(components[1]), Mode(components[0]), Mode(components[2])]);

        static uint Mode(JxlJpegComponent component) =>
            (component.HSampFactor, component.VSampFactor) switch
            {
                (1, 1) => 0,
                (2, 2) => 1,
                (2, 1) => 2,
                (1, 2) => 3,
                _ => throw new ArgumentException("The JPEG's sampling factors have no channel mode."),
            };
    }
}
