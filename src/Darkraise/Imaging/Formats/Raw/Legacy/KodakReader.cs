// Origin: https://dechifro.org/dcraw/dcraw.c (lossless_jpeg_load_raw, packed_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.Imaging.Formats.Raw.MediumFormat;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Legacy;

/// <summary>
/// Reads Kodak's files: the DCR and TIFF files of the DCS cameras, compressed by Kodak's own method or as lossless JPEG, and
/// the KDC files of the EasyShare cameras and the DC120.
/// </summary>
internal sealed class KodakReader : IRawFormatReader
{
    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.KodakRaw];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        return KodakFile.Color(tiff, KodakDirectory.Find(tiff));
    }

    public SizeI ReadSize(IByteSource source, RawDecodeContext context) =>
        KodakFile.Read(source, context).Picture.Size(context.Limits);

    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        KodakFile file = KodakFile.Read(source, context);
        (VendorPicture picture, RawStream stream) = (file.Picture, file.Stream);
        return file.Form switch
        {
            KodakForm.Packed => picture.Decode(
                source,
                new PackedLayout(stream.Offset, ((long)picture.Width * stream.Bits + 7) / 8, stream.Bits, 1),
                context
            ),
            KodakForm.Dc120 => picture.Decode(
                source,
                stream,
                stream.Bits,
                context,
                frame => KodakDc120Decoder.Decode(source, stream.Offset, frame, context)
            ),
            KodakForm.Kodak65000 => picture.Decode(
                source,
                stream,
                Kodak65000Decoder.LeastBits,
                context,
                frame => Kodak65000Decoder.Decode(source, stream, file.Table, file.LittleEndian, frame, context)
            ),
            _ => picture.Decode(source, stream, 1, context, frame => DecodeJpeg(source, file, frame, context)),
        };
    }

    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context) =>
        RgbPreviews.Read(VendorTiff.Open(source, 0, context), source.Length);

    private static void DecodeJpeg(IByteSource source, KodakFile file, RawFrame frame, RawDecodeContext context)
    {
        const int LosslessJpeg = 7;
        var layout = new RawSegmentLayout
        {
            Compression = LosslessJpeg,
            BitsPerSample = file.Stream.Bits,
            IntegersAsFloats = false,
            LittleEndian = file.LittleEndian,
            SegmentWidth = frame.Width,
            SegmentHeight = frame.Height,
            Offsets = [file.Stream.Offset],
            ByteCounts = [file.Stream.Length],
        };
        RawSegments.Decode(source, layout, frame, context);
        if (file.Table is not { } table)
            return;

        for (int y = 0; y < frame.Height; y++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            Span<ushort> row = frame.Row(y);
            for (int x = 0; x < row.Length; x++)
            {
                if (row[x] < table.Length)
                    row[x] = table[row[x]];
            }
        }
    }
}
