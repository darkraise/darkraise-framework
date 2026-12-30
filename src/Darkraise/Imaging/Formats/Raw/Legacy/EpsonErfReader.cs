// Origin: https://dechifro.org/dcraw/dcraw.c (parse_makernote, packed_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.MediumFormat;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Legacy;

/// <summary>Reads the ERF files of Epson's R-D1.</summary>
internal sealed class EpsonErfReader : IRawFormatReader
{
    // Packed samples with a byte that holds none after every ten.
    private const int PackedInTens = 32769;
    private const int Bits = 12;

    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.EpsonErf];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        return Color(tiff, tiff.OpenMakerNote());
    }

    public SizeI ReadSize(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        return Read(tiff, PictureOf(tiff)).Size(context.Limits);
    }

    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        TiffIfd raw = PictureOf(tiff);
        VendorPicture picture = Read(tiff, raw);
        if (tiff.Value(raw, 259) is not PackedInTens and var compression)
            throw new UnsupportedFormatException($"Epson raw samples of TIFF compression {compression} are not supported.");

        long rowBytes = ((long)picture.Width * Bits + 7) / 8 * 16 / 15;
        var layout = new PackedLayout(tiff.Value(raw, 273), rowBytes, Bits, 1) { ByteAfterTenSamples = true };
        return picture.Decode(source, layout, context);
    }

    // The maker note names a JPEG too, but its first byte is overwritten.
    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context) =>
        RgbPreviews.Read(VendorTiff.Open(source, 0, context), source.Length);

    private static RawCameraColor Color(VendorTiff tiff, MakerNote? note)
    {
        const ushort ImageProcessing = 0xE80;
        const int ProcessingBytes = 256;
        const int GainsAt = 48;
        ReadOnlySpan<byte> bytes = note is null ? [] : note.Bytes(ImageProcessing);
        if (bytes.Length != ProcessingBytes)
            return VendorFacts.Color(tiff.Make, tiff.Model, []);

        // dcraw's factors, 508 * 1.078 and 382 * 1.173, are those of Olympus's cameras with the same note.
        const double Red = 567.0 / 0x10000;
        const double Blue = 431.0 / 0x10000;
        return VendorFacts.Color(
            tiff.Make,
            tiff.Model,
            [Read16(note!, bytes, GainsAt) * Red, 1, Read16(note!, bytes, GainsAt + sizeof(ushort)) * Blue]
        );
    }

    // The note states the size of the part to show and the sensor's edges, left, top, right and bottom: the part is in the
    // middle. Null when it does not say so.
    private static RectI? Crop(MakerNote? note)
    {
        const ushort Width = 0x20B;
        const ushort Height = 0x20C;
        const ushort Edges = 0x400;
        const int EdgesBytes = 4 * sizeof(ushort);
        if (
            note?.Integers(Width) is not [> 0 and var width]
            || note.Integers(Height) is not [> 0 and var height]
            || note.Bytes(Edges) is not { Length: EdgesBytes } edges
        )
        {
            return null;
        }

        (int left, int top) = (Read16(note, edges, 0), Read16(note, edges, 2));
        (int right, int bottom) = (Read16(note, edges, 4), Read16(note, edges, 6));
        return width <= right - left && height <= bottom - top
            ? new RectI((left + right - (int)width) / 2, (top + bottom - (int)height) / 2, (int)width, (int)height)
            : null;
    }

    private static int Read16(MakerNote note, ReadOnlySpan<byte> bytes, int at) =>
        note.LittleEndian ? bytes[at] | bytes[at + 1] << 8 : bytes[at] << 8 | bytes[at + 1];

    private static VendorPicture Read(VendorTiff tiff, TiffIfd raw)
    {
        const ushort Pattern = 33422;
        const ushort Blacks = 0x401;
        const int Places = 4;
        if (tiff.Value(raw, 258) is not Bits and var bits)
            throw new UnsupportedFormatException($"Epson raw samples of {bits} bits are not supported, only those of {Bits}.");

        MakerNote? note = tiff.OpenMakerNote();
        int width = tiff.Side(raw, 256);
        int height = tiff.Side(raw, 257);
        (RectI area, RectI crop) = VendorPicture.Place(width, height, new RectI(0, 0, width, height), Crop(note));
        byte[] colors = Array.ConvertAll(tiff.Values(raw, Pattern), color => (byte)Math.Min(color, byte.MaxValue));
        long[] blacks = note?.Integers(Blacks) ?? [];
        var levels = new FileLevels
        {
            Bits = Bits,
            Black = blacks.Length == Places ? Array.ConvertAll(blacks, level => (int)Math.Clamp(level, 0, ushort.MaxValue)) : [],
        };
        var facts = new RawFrameFacts
        {
            Mosaic = BayerPlaces.Find(colors) ?? BayerPlaces.Rggb,
            ActiveArea = area,
            Crop = crop,
            Levels = VendorFacts.Levels(tiff.Make, tiff.Model, levels),
            Color = Color(tiff, note),
            Orientation = tiff.Orientation,
        };
        return new VendorPicture(width, height, facts);
    }

    private static TiffIfd PictureOf(VendorTiff tiff) =>
        tiff.Picture ?? throw new MalformedFileException("The Epson file has no raw picture.");
}
