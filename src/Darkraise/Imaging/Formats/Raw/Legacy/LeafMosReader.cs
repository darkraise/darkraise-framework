// Origin: https://dechifro.org/dcraw/dcraw.c (identify, romm_coeff, leaf_hdr_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Legacy;

/// <summary>Reads the MOS files of Leaf's digital backs: one shot, as 16-bit words or as lossless JPEG.</summary>
internal sealed class LeafMosReader : IRawFormatReader
{
    private const int Bits = 16;
    private const int Uncompressed = 1;
    private const int LeafJpeg = 99;
    private const int LosslessJpeg = 7;

    // To linear sRGB.
    private static ReadOnlySpan<double> RommToRgb =>
        [2.034193, -0.727420, -0.306766, -0.228811, 1.231729, -0.002922, -0.008565, -0.153273, 1.161839];

    // By the quarter turns of the stored samples and the place of red.
    private static readonly RawMosaic[] s_mosaics = [BayerPlaces.Rggb, BayerPlaces.Grbg, BayerPlaces.Bggr, BayerPlaces.Gbrg];

    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.LeafMos];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        return Color(tiff, PictureOf(tiff), LeafRecords.Read(source, tiff, context));
    }

    public SizeI ReadSize(IByteSource source, RawDecodeContext context) => Read(source, context, out _).Size(context.Limits);

    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        VendorPicture picture = Read(source, context, out RawSegmentLayout layout);
        long first = layout.Offsets.Length == 0 ? 0 : layout.Offsets.Min();
        var stream = new RawStream(first, Sum(layout.ByteCounts), Bits);
        int leastBits = layout.Compression == Uncompressed ? Bits : 1;
        return picture.Decode(source, stream, leastBits, context, frame => RawSegments.Decode(source, layout, frame, context));
    }

    // The backs store the preview upright, whatever the turn of the samples.
    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        (long offset, long length) = LeafRecords.Read(source, tiff, context).Preview;
        return VendorPreviews.Find(source, offset, (ulong)length, 1) is { } preview ? [preview] : [];
    }

    private static VendorPicture Read(IByteSource source, RawDecodeContext context, out RawSegmentLayout layout)
    {
        const ushort Samples = 277;
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        TiffIfd raw = PictureOf(tiff);
        LeafRecords records = LeafRecords.Read(source, tiff, context);
        int width = tiff.Side(raw, 256);
        int height = tiff.Side(raw, 257);
        if (tiff.Value(raw, Samples) > 1 || records.Planes > 1)
            throw new UnsupportedFormatException("Leaf files of several shots are not supported.");
        if (tiff.Bits(raw, 258) != Bits)
            throw new UnsupportedFormatException("Leaf raw samples of another depth than 16 bits are not supported.");
        if ((width | height) == 2048 || (width, height) is (3144, 2060) or (2060, 3144))
        {
            throw new UnsupportedFormatException(
                $"Leaf's multi-shot backs CatchLight, DCB2 and Cantare, whose pictures are {width}x{height}, are not supported."
            );
        }

        layout = Layout(tiff, raw, width, height);
        (RectI area, RawMosaic? border) = Sensor(width, height);
        (area, RectI crop) = VendorPicture.Place(width, height, area, null);
        var facts = new RawFrameFacts
        {
            Mosaic = border ?? s_mosaics[records.StoredQuarterTurns + records.RedPlace & 3],
            ActiveArea = area,
            Crop = crop,
            Levels = VendorFacts.Levels(
                tiff.Make,
                ModelOf(tiff, raw, records),
                new FileLevels { Bits = Bits, White = White(source, layout) }
            ),
            Color = Color(tiff, raw, records),
            Orientation = records.Orientation ?? tiff.Orientation,
        };
        return new VendorPicture(width, height, facts);
    }

    private static RawSegmentLayout Layout(VendorTiff tiff, TiffIfd raw, int width, int height)
    {
        int compression = tiff.Value(raw, 259) switch
        {
            Uncompressed => Uncompressed,
            LeafJpeg => LosslessJpeg,
            var other => throw new UnsupportedFormatException($"Leaf raw samples of TIFF compression {other} are not supported."),
        };
        bool isTiled = raw.Find(324) is not null;
        return new RawSegmentLayout
        {
            Compression = compression,
            BitsPerSample = Bits,
            IntegersAsFloats = false,
            LittleEndian = tiff.Reader.LittleEndian,
            SegmentWidth = isTiled ? tiff.Side(raw, 322) : width,
            SegmentHeight =
                isTiled ? tiff.Side(raw, 323)
                : raw.Find(278) is not null ? Math.Min(tiff.Side(raw, 278), height)
                : height,
            Offsets = Places(isTiled ? (ushort)324 : (ushort)273),
            ByteCounts = Places(isTiled ? (ushort)325 : (ushort)279),
        };

        long[] Places(ushort tag) => Array.ConvertAll(tiff.Values(raw, tag), place => (long)Math.Min(place, long.MaxValue));
    }

    // The 6 MP sensors with covered borders; of the others the whole picture is lit.
    private static (RectI Area, RawMosaic? Mosaic) Sensor(int width, int height) =>
        width switch
        {
            2116 => (new RectI(55, 30, width - 110, height - 60), BayerPlaces.Gbrg),
            3171 => (new RectI(24, 24, width - 48, height - 48), BayerPlaces.Bggr),
            _ => (new RectI(0, 0, width, height), null),
        };

    private static int White(IByteSource source, RawSegmentLayout layout)
    {
        const int HalfRangeBits = 15;
        bool isHalf =
            layout is { Compression: LosslessJpeg, Offsets: [var offset, ..], ByteCounts: [var length, ..] }
            && JpegFrame.Read(source, offset, length) is { Bits: HalfRangeBits };
        return isHalf ? 0x1FFF : 0x3FFF;
    }

    private static string ModelOf(VendorTiff tiff, TiffIfd raw, LeafRecords records) =>
        tiff.Value(raw, 256) is 2116 or 3171 ? "Valeo 6"
        : records.Model.Length != 0 ? records.Model
        : tiff.Model;

    // The matrix of the file goes from the balanced samples to an RGB; the table's, from daylight, counts before it.
    private static RawCameraColor Color(VendorTiff tiff, TiffIfd raw, LeafRecords records)
    {
        string model = ModelOf(tiff, raw, records);
        RawCameraColor color = VendorFacts.Color(tiff.Make, model, records.Gains);
        if (
            records.CameraToRomm is not { Length: 9 } stated
            || (CameraTable.TryFind(tiff.Make, model, out var camera) && camera.HasMatrix)
        )
            return color;

        double[] product = new double[9];
        CameraColorBuilder.Multiply(RommToRgb, stated, product);
        float[] matrix = new float[12];
        for (int i = 0; i < product.Length; i++)
            matrix[i / 3 * 4 + i % 3] = (float)product[i];
        if (!Array.TrueForAll(matrix, float.IsFinite))
            return color;

        // As VendorFacts has it for a matrix from balanced samples: the balance stands for the answer to daylight.
        bool isBalanceStated = color.CamMul[1] > 0;
        return color with
        {
            RgbCam = matrix,
            PreMul = isBalanceStated ? [.. color.CamMul.Select(gain => gain / color.CamMul[1])] : color.PreMul,
        };
    }

    private static long Sum(long[] lengths)
    {
        long sum = 0;
        foreach (long length in lengths)
            sum += Math.Min(length, uint.MaxValue);
        return sum;
    }

    private static TiffIfd PictureOf(VendorTiff tiff) =>
        tiff.Picture ?? throw new MalformedFileException("The Leaf file has no raw picture.");
}
