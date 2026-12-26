// Origin: https://dechifro.org/dcraw/dcraw.c (parse_makernote, apply_tiff)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Pentax;

/// <summary>Reads Pentax's PEF files, compressed and not, of colour and monochrome sensors.</summary>
internal sealed class PentaxPefReader : IRawFormatReader
{
    private const int Uncompressed = 1;

    // PackBits elsewhere; the first cameras with 6 megapixels name their packed 12 bits so.
    private const int Packed = 32773;
    private const int LinearRaw = 34892;

    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.PentaxPef];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        return Color(tiff, tiff.OpenMakerNote());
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
        switch (tiff.Value(raw, 259))
        {
            case PentaxDecoder.Compression:
                return Decode(source, stream, picture, note, context);
            case Uncompressed or Packed:
                return picture.Decode(source, Layout(stream, picture, tiff.Reader.LittleEndian), context);
            case var other:
                throw new UnsupportedFormatException($"Pentax raw samples of TIFF compression {other} are not supported.");
        }
    }

    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context) =>
        VendorTiff.Open(source, 0, context).Previews();

    /// <summary>The compressed picture of a PEF, which Samsung's twins of Pentax's cameras write under their own name.</summary>
    public static RawFrame Decode(
        IByteSource source,
        RawStream stream,
        VendorPicture picture,
        MakerNote? note,
        RawDecodeContext context
    )
    {
        RawHuffmanTable table = PentaxDecoder.ReadTable(note);
        return picture.Decode(source, stream, 1, context, frame => PentaxDecoder.Decode(source, stream, table, frame, context));
    }

    /// <summary>The colour facts: gains of red, two greens and blue in the maker note.</summary>
    public static RawCameraColor Color(VendorTiff tiff, MakerNote? note)
    {
        const ushort Gains = 0x201;

        // The daylight gains of the camera's row would tint the picture of a sensor without filters.
        if (tiff.Picture is { } raw && tiff.Value(raw, 262) == LinearRaw)
            return CameraColorBuilder.WithoutMatrix([], tiff.Make, tiff.Model);
        return VendorFacts.Color(
            tiff.Make,
            tiff.Model,
            note?.Integers(Gains) is [var red, var green, _, var blue] ? [red, green, blue] : []
        );
    }

    /// <summary>The facts of the picture in <paramref name="raw"/>.</summary>
    public static VendorPicture Read(VendorTiff tiff, TiffIfd raw, MakerNote? note)
    {
        const ushort Blacks = 0x200;
        const ushort CropCorner = 0x38;
        const ushort CropSize = 0x39;
        int width = tiff.Side(raw, 256);
        int height = tiff.Side(raw, 257);
        bool isMonochrome = tiff.Value(raw, 262) == LinearRaw;
        (RectI area, RawMosaic mosaic) = PentaxSensor.Find(tiff.Model, width, height);
        RectI? crop =
            note?.Integers(CropCorner) is [var left, var top] && note.Integers(CropSize) is [var across, var down]
                ? new RectI((int)left, (int)top, (int)across, (int)down)
                : null;
        (area, RectI shown) = VendorPicture.Place(width, height, area, crop);
        int[] black = note?.Integers(Blacks) is [var red, var greenOfRed, var greenOfBlue, var blue]
            ? BayerPlaces.Levels(mosaic, (int)red, (int)greenOfRed, (int)greenOfBlue, (int)blue)
            : [];
        var facts = new RawFrameFacts
        {
            Mosaic = isMonochrome ? null : mosaic,
            ActiveArea = area,
            Crop = shown,
            Levels = VendorFacts.Levels(tiff.Make, tiff.Model, new FileLevels { Bits = tiff.Bits(raw, 258), Black = black }),
            Color = Color(tiff, note),
            Orientation = tiff.Orientation,
        };
        return new VendorPicture(width, height, facts);
    }

    // 12 bits in words of the file's byte order, or packed.
    private static PackedLayout Layout(RawStream stream, VendorPicture picture, bool littleEndian)
    {
        long words = (long)picture.Width * sizeof(ushort);
        return stream.Length >= words * picture.Height
            ? new PackedLayout(stream.Offset, words, stream.Bits, 1) { IsWords = true, BigEndianWords = !littleEndian }
            : new PackedLayout(stream.Offset, ((long)picture.Width * stream.Bits + 7) / 8, stream.Bits, 1);
    }

    private static TiffIfd PictureOf(VendorTiff tiff) =>
        tiff.Picture ?? throw new MalformedFileException("The Pentax file has no raw picture.");
}
