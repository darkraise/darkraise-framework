// Origin: https://dechifro.org/dcraw/dcraw.c (identify, parse_tiff_ifd)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Panasonic;

/// <summary>Reads Panasonic's RAW and RW2 files and Leica's RWL, which are the same under another name.</summary>
internal sealed class PanasonicRw2Reader : IRawFormatReader
{
    private const ushort FormatTag = 0x2D;
    private const ushort StripTag = 273;
    private const ushort PacketsTag = 280;

    // Packets, and after them four compressions of LibRaw's.
    private const int LastPacketFormat = 4;
    private const int LastFormat = 8;

    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.PanasonicRw2];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context) => Color(VendorTiff.Open(source, 0, context));

    public SizeI ReadSize(IByteSource source, RawDecodeContext context) =>
        Read(VendorTiff.Open(source, 0, context)).Size(context.Limits);

    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        TiffIfd raw = tiff.Directories[0];
        VendorPicture picture = Read(tiff);
        long packets = tiff.Value(raw, PacketsTag);
        long format = tiff.Value(raw, FormatTag);
        if (format > LastFormat)
            throw new UnsupportedFormatException($"Panasonic raw format {format} is not supported.");
        if (format > LastPacketFormat)
        {
            var stream = new RawStream(packets, source.Length - packets, BitsOf(tiff));
            return picture.Decode(
                source,
                stream,
                1,
                context,
                frame => LaterDecoders.Panasonic(source, stream, (int)format, tiff.Reader, raw, frame, context)
            );
        }

        const int Turn = 0x2008;
        if (packets != 0)
            return ReadPackets(source, packets, Turn, picture, context);

        long strip = tiff.Value(raw, StripTag);
        return IsPackets(source.Length - strip, picture)
            ? ReadPackets(source, strip, 0, picture, context)
            : picture.Decode(source, Layout(strip, tiff.Value(raw, 279), picture), context);
    }

    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context)
    {
        const ushort Preview = 0x2E;
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        var previews = new List<RawPreview>(tiff.Previews());
        if (
            tiff.Directories[0].Find(Preview) is { IsInline: false } entry
            && VendorPreviews.Find(source, (long)Math.Min(entry.ValueOrOffset, long.MaxValue), entry.Count, tiff.Orientation)
                is { } preview
        )
        {
            previews.Add(preview);
        }

        return previews;
    }

    private static RawFrame ReadPackets(
        IByteSource source,
        long offset,
        int turn,
        VendorPicture picture,
        RawDecodeContext context
    )
    {
        const int LeastBits = 9;
        var stream = new RawStream(offset, PanasonicPackets.StoredBytes(picture.Width, picture.Height), 12);
        if (stream.Length > context.Limits.MaxInputBytes)
        {
            throw new ImageLimitExceededException(
                $"The Panasonic packets take {stream.Length} bytes; a decode may read {context.Limits.MaxInputBytes}."
            );
        }

        return picture.Decode(
            source,
            stream,
            LeastBits,
            context,
            frame => PanasonicPackets.Decode(source, offset, turn, frame, context)
        );
    }

    // By the length of the file alone, as dcraw tells them.
    private static bool IsPackets(long stored, VendorPicture picture)
    {
        long row = picture.Width * 8L / 7;
        return row != 0 && stored / row == picture.Height;
    }

    // Groups of ten samples in units of three bytes with a byte after each, or 12 bits in the high ones of a word.
    private static PackedLayout Layout(long offset, long stored, VendorPicture picture) =>
        stored * 5 == (long)picture.Width * picture.Height * 8
            ? new PackedLayout(offset, picture.Width * 8L / 5, 12, 3) { ByteAfterTenSamples = true, ColumnSwap = 1 }
            : new PackedLayout(offset, picture.Width * 2L, 12, 1) { IsWords = true, WordShift = 4 };

    private static RawCameraColor Color(VendorTiff tiff)
    {
        const ushort Balance = 0x27;
        TiffIfd raw = tiff.Directories[0];
        double[] gains = [tiff.Value(raw, 0x24), tiff.Value(raw, 0x25), tiff.Value(raw, 0x26)];

        // Older cameras: red and blue in 256ths of green.
        if (gains[0] == 0)
            gains = [tiff.Value(raw, 0x11), 256, tiff.Value(raw, 0x12)];
        if (gains[0] == 0 && raw.Find(Balance) is { Count: >= 50 } entry)
        {
            Span<byte> table = stackalloc byte[18];
            try
            {
                tiff.Reader.ReadBytes(entry, table);
            }
            catch (MalformedFileException)
            {
                table.Clear();
            }

            for (int i = 0; i < gains.Length; i++)
                gains[i] = table[12 + i * 2] | table[13 + i * 2] << 8;
        }

        return VendorFacts.Color(tiff.Make, tiff.Model, gains);
    }

    private static int BitsOf(VendorTiff tiff)
    {
        const ushort Tag = 0x0A;
        return tiff.Value(tiff.Directories[0], Tag) == 0 ? 12 : tiff.Bits(tiff.Directories[0], Tag);
    }

    /// <summary>The facts of the picture, which are in the first directory.</summary>
    public static VendorPicture Read(VendorTiff tiff)
    {
        TiffIfd raw = tiff.Directories[0];
        int width = tiff.Side(raw, 2);
        int height = tiff.Side(raw, 3);
        (RectI area, RectI? crop) = PanasonicSensor.Find(tiff, raw, width, height);
        RawMosaic mosaic = PanasonicSensor.Mosaic((int)tiff.Value(raw, 9), area);
        (area, RectI shown) = VendorPicture.Place(width, height, area, crop);
        var facts = new RawFrameFacts
        {
            Mosaic = mosaic,
            ActiveArea = area,
            Crop = shown,
            Levels = VendorFacts.Levels(
                tiff.Make,
                tiff.Model,
                new FileLevels
                {
                    Bits = BitsOf(tiff),
                    Black = Black(tiff, raw, mosaic),
                    White = White(tiff, raw),
                }
            ),
            Color = Color(tiff),
            Orientation = tiff.Orientation,
        };
        return new VendorPicture(width, height, facts);
    }

    private static int[] Black(VendorTiff tiff, TiffIfd raw, RawMosaic mosaic)
    {
        // The packets of format 4 hold samples 15 above what the file states.
        const int PacketBlack = 15;
        (long red, long green, long blue) = (tiff.Value(raw, 0x1C), tiff.Value(raw, 0x1D), tiff.Value(raw, 0x1E));
        if (red == 0 || green == 0 || blue == 0)
            return [];

        int more = tiff.Value(raw, FormatTag) == LastPacketFormat ? PacketBlack : 0;
        return BayerPlaces.Levels(mosaic, Level(red), Level(green), Level(green), Level(blue));

        int Level(long stated) => (int)Math.Min(stated, ushort.MaxValue) + more;
    }

    // Up to the limit of linearity the newest formats state; the older ones state more than their samples reach.
    private static int White(VendorTiff tiff, TiffIfd raw)
    {
        const int FirstWithLimit = 6;
        const int Full = 16383;
        if (tiff.Value(raw, FormatTag) < FirstWithLimit)
            return 0;

        long limit = Math.Max(tiff.Value(raw, 0x0E), Math.Max(tiff.Value(raw, 0x0F), tiff.Value(raw, 0x10)));
        return (int)Math.Min(limit == Full ? Full - 64 : limit, ushort.MaxValue);
    }
}
