// Origin: https://dechifro.org/dcraw/dcraw.c (apply_tiff, identify, parse_makernote, crop_masked_pixels)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Pentax;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Samsung;

/// <summary>Reads Samsung's SRW files, and the PEF files of the GX cameras, which are Pentax's.</summary>
internal sealed class SamsungSrwReader : IRawFormatReader
{
    // The samples of 32770 and 32773 are compressed only in a directory that has a table of rows, too; the older cameras name
    // uncompressed ones by these numbers. 32769 has a byte after every ten samples of 12 bits.
    private const int Grouped = 32769;
    private const int RowTable = 32770;
    private const int Huffman = 32772;
    private const int Groups = 32773;
    private const ushort RowTableTag = 40976;

    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.SamsungSrw];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        MakerNote? note = tiff.OpenMakerNote();
        return tiff.Picture is { } raw && IsPentax(tiff, raw) ? PentaxPefReader.Color(tiff, note) : Color(tiff, note);
    }

    public SizeI ReadSize(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        return Read(tiff, PictureOf(tiff), tiff.OpenMakerNote()).Size(context.Limits);
    }

    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        TiffIfd raw = PictureOf(tiff);
        MakerNote? note = tiff.OpenMakerNote();
        VendorPicture picture = Read(tiff, raw, note);
        var stream = new RawStream(tiff.Value(raw, 273), tiff.Value(raw, 279), tiff.Bits(raw, 258));
        if (IsPentax(tiff, raw))
            return PentaxPefReader.Decode(source, stream, picture, note, context);

        bool hasTable = raw.Find(RowTableTag) is not null;
        switch (tiff.Value(raw, 259))
        {
            case RowTable when hasTable:
                long table = tiff.Value(raw, RowTableTag);
                return Decode(frame => SamsungRowTableDecoder.Decode(source, stream, table, frame, context));
            case Huffman:
                return Decode(frame => SamsungHuffmanDecoder.Decode(source, stream, frame, context));
            case Groups when hasTable:
                return Decode(frame => SamsungGroupDecoder.Decode(source, stream, frame, context));
            case (0 or 1 or Grouped or RowTable or Groups) and var compression:
                RawFrame frame = picture.Decode(source, Layout(tiff, compression, stream, picture), context);
                return Measure(tiff, frame);
            case var other:
                throw new UnsupportedFormatException($"Samsung raw samples of TIFF compression {other} are not supported.");
        }

        RawFrame Decode(Action<RawFrame> fill) => picture.Decode(source, stream, 1, context, fill);
    }

    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context) =>
        VendorTiff.Open(source, 0, context).Previews();

    private static TiffIfd PictureOf(VendorTiff tiff) =>
        tiff.Picture ?? throw new MalformedFileException("The Samsung file has no raw picture.");

    private static bool IsPentax(VendorTiff tiff, TiffIfd raw) => tiff.Value(raw, 259) == PentaxDecoder.Compression;

    // 14 bits are packed when the strip is as long as that, and words of the file's order otherwise. The EX2F calls words
    // with an empty lowest bit grouped, too.
    private static PackedLayout Layout(VendorTiff tiff, long compression, RawStream stream, VendorPicture picture)
    {
        const int WideSensor = 5632;
        (int width, int bits) = (picture.Width, stream.Bits);
        long rowBytes = (long)width * bits / 8;
        if (bits == 12 && compression == Grouped && stream.Length >= width * 2L * picture.Height)
            return new PackedLayout(stream.Offset, width * 2L, bits, 1) { IsWords = true, WordShift = 1 };
        if (bits == 12 && width == WideSensor)
            return new PackedLayout(stream.Offset, rowBytes, bits, 3) { ColumnSwap = 1 };
        if (bits == 12 || bits == 14 && stream.Length * 4 == (long)width * picture.Height * 7)
        {
            if (compression != Grouped)
                return new PackedLayout(stream.Offset, rowBytes, bits, 1);
            if (bits != 12)
                throw new UnsupportedFormatException($"Samsung raw samples of {bits} bits in groups of ten are not supported.");
            return new PackedLayout(stream.Offset, rowBytes * 16 / 15, bits, 1) { ByteAfterTenSamples = true };
        }

        bool isLittle = width == WideSensor || SamsungSensor.HasLittleEndianWords(tiff.Model) || tiff.Reader.LittleEndian;
        return new PackedLayout(stream.Offset, width * 2L, bits, 1) { IsWords = true, BigEndianWords = !isLittle };
    }

    // The NX10 and its siblings have covered columns at both sides, whose samples count before what the file states.
    private static RawFrame Measure(VendorTiff tiff, RawFrame frame)
    {
        if (frame.Width != SamsungSensor.CoveredWidth)
            return frame;

        try
        {
            RawFrameFacts facts = frame.Facts;
            RectI area = facts.ActiveArea;
            ReadOnlySpan<RectI> covered =
            [
                new(0, area.Y, area.X, area.Height),
                new(area.Right, area.Y, frame.Width - area.Right, area.Height),
            ];
            if (MaskedBlack.Measure(frame, area, covered) is { } black)
            {
                // Every packed form of this sensor has 12 bits.
                RawLevels levels = VendorFacts.Levels(tiff.Make, tiff.Model, new FileLevels { Bits = 12, Black = black });
                frame.Facts = facts with { Levels = levels };
            }

            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    private static RawCameraColor Color(VendorTiff tiff, MakerNote? note)
    {
        const ushort Gains = 0xA021;
        long[] key = Key(note);
        return VendorFacts.Color(
            tiff.Make,
            tiff.Model,
            note?.Integers(Gains) is [var red, var green, _, var blue] ? [red - key[0], green - key[1], blue - key[3]] : []
        );
    }

    private static VendorPicture Read(VendorTiff tiff, TiffIfd raw, MakerNote? note)
    {
        if (IsPentax(tiff, raw))
            return PentaxPefReader.Read(tiff, raw, note);

        int width = tiff.Side(raw, 256);
        int height = tiff.Side(raw, 257);
        int bits = tiff.Bits(raw, 258);
        (RectI area, RawMosaic mosaic) = SamsungSensor.Find(tiff, raw, width, height, bits);
        (area, RectI shown) = VendorPicture.Place(width, height, area, SamsungSensor.Crop(tiff, note));
        var facts = new RawFrameFacts
        {
            Mosaic = mosaic,
            ActiveArea = area,
            Crop = shown,
            Levels = VendorFacts.Levels(tiff.Make, tiff.Model, new FileLevels { Bits = bits, Black = Black(note, mosaic) }),
            Color = Color(tiff, note),
            Orientation = tiff.Orientation,
        };
        return new VendorPicture(width, height, facts);
    }

    private static int[] Black(MakerNote? note, RawMosaic mosaic)
    {
        const ushort Blacks = 0xA028;
        long[] key = Key(note);
        return note?.Has(0xA020) == true && note.Integers(Blacks) is [var red, var greenOfRed, var greenOfBlue, var blue]
            ? BayerPlaces.Levels(mosaic, Level(red, 0), Level(greenOfRed, 1), Level(greenOfBlue, 2), Level(blue, 3))
            : [];

        int Level(long stated, int color) => (int)Math.Clamp(stated - key[color], 0, ushort.MaxValue);
    }

    // The note adds these numbers to its levels and gains, for red, two greens and blue.
    private static long[] Key(MakerNote? note)
    {
        const ushort Keys = 0xA020;
        return note?.Integers(Keys) is { Length: >= 4 } key ? key : [0, 0, 0, 0];
    }
}
