using System.Buffers.Binary;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Tga;

// What a pixel of the file stores: an index into the colour map, a colour, or a gray value.
internal enum TgaContent
{
    Mapped,
    Color,
    Gray,
}

// The 18-byte header, checked: image types 1, 2 and 3 and their run-length forms 9, 10 and 11; an 8-bit index into a
// colour map of 15, 16, 24 or 32-bit entries, a colour of 15, 16, 24 or 32 bits, or gray of 8 bits or of 16 with
// alpha. The image id is skipped. Palette and Opaque are what a decode adds from the colour map and the extension
// area, which Identify never reads.
internal readonly record struct TgaHeader(
    int Width,
    int Height,
    TgaContent Content,
    bool RunLength,
    int Bits,
    bool TopDown,
    bool RightToLeft,
    int MapFirst,
    int MapLength,
    int MapBits,
    long MapOffset,
    long PixelOffset
)
{
    internal const int Bytes = 18;

    private const int FooterBytes = 26;
    private const int AttributesAt = 494;
    private const uint OpaqueBlack = 0xFF000000u;

    // The colour of each index a pixel can hold, as blue, green << 8, red << 16 and alpha << 24.
    internal uint[] Palette { get; init; } = [];

    // The extension area says the stored alpha holds nothing.
    internal bool Opaque { get; init; }

    internal int PixelBytes => (Bits + 7) / 8;

    internal PixelFormat Format =>
        Content != TgaContent.Gray ? PixelFormat.Bgra8
        : Bits == 8 ? PixelFormat.Gray8
        : PixelFormat.GrayAlpha8;

    internal int OutputBytes =>
        Content != TgaContent.Gray ? 4
        : Bits == 8 ? 1
        : 2;

    // A 15 or 16-bit colour holds five bits a channel; a colour-mapped image reports its index depth.
    internal int SampleBits => Content == TgaContent.Color && Bits <= 16 ? 5 : 8;

    internal bool StoresAlpha =>
        Content switch
        {
            TgaContent.Mapped => MapBits == 32,
            TgaContent.Color => Bits == 32,
            _ => Bits == 16,
        };

    // The test of a sniff that comes with a TGA extension: colour map type 0 or 1, a type this codec decodes, a
    // depth a TGA has, and a size that is not zero.
    internal static bool Plausible(ReadOnlySpan<byte> head) =>
        head.Length >= Bytes
        && head[1] <= 1
        && head[2] is 1 or 2 or 3 or 9 or 10 or 11
        && head[16] is 8 or 15 or 16 or 24 or 32
        && (head[12] | head[13]) != 0
        && (head[14] | head[15]) != 0;

    internal static TgaHeader Parse(ReadOnlySpan<byte> head, long sourceLength, DecodeLimits limits)
    {
        if (head.Length < Bytes)
            throw new MalformedFileException("The TGA header is truncated.");
        int idLength = head[0];
        int mapType = head[1];
        int type = head[2];
        int mapFirst = BinaryPrimitives.ReadUInt16LittleEndian(head[3..]);
        int mapLength = BinaryPrimitives.ReadUInt16LittleEndian(head[5..]);
        int mapBits = head[7];
        int width = BinaryPrimitives.ReadUInt16LittleEndian(head[12..]);
        int height = BinaryPrimitives.ReadUInt16LittleEndian(head[14..]);
        int bits = head[16];
        int descriptor = head[17];

        if (type is 32 or 33)
            throw new UnsupportedFormatException($"A TGA of the compressed image type {type} is not supported.");
        TgaContent content = type switch
        {
            1 or 9 => TgaContent.Mapped,
            2 or 10 => TgaContent.Color,
            3 or 11 => TgaContent.Gray,
            _ => throw new MalformedFileException($"The TGA image type {type} holds no image this codec knows."),
        };
        if (mapType > 1)
            throw new MalformedFileException($"The TGA colour map type {mapType} is not 0 or 1.");
        if (content == TgaContent.Mapped && bits is 15 or 16)
            throw new UnsupportedFormatException($"A colour-mapped TGA with {bits}-bit indices is not supported.");
        bool depthFits = content switch
        {
            TgaContent.Mapped => bits == 8,
            TgaContent.Color => bits is 15 or 16 or 24 or 32,
            _ => bits is 8 or 16,
        };
        if (!depthFits)
            throw new MalformedFileException($"A TGA of image type {type} cannot hold {bits} bits per pixel.");
        if (content == TgaContent.Mapped)
        {
            if (mapType == 0 || mapLength == 0)
                throw new MalformedFileException("The colour-mapped TGA has no colour map.");
            if (mapBits is not (15 or 16 or 24 or 32))
                throw new MalformedFileException($"A TGA colour map cannot hold entries of {mapBits} bits.");
        }
        if (width == 0 || height == 0)
            throw new MalformedFileException($"The TGA declares an invalid size {width}x{height}.");
        if ((descriptor & 0xC0) != 0)
            throw new UnsupportedFormatException("A TGA with interleaved rows is not supported.");
        limits.CheckImage(width, height);

        // A colour map is stored whenever the header declares one, whether or not the image type uses it.
        long mapOffset = Bytes + idLength;
        long mapBytes = mapType == 1 ? (long)mapLength * ((mapBits + 7) / 8) : 0;
        if (mapBytes > 0 && mapOffset + mapBytes > sourceLength)
            throw new MalformedFileException("The TGA colour map is cut by the end of the file.");

        return new TgaHeader(
            width,
            height,
            content,
            RunLength: type >= 9,
            bits,
            TopDown: (descriptor & 0x20) != 0,
            RightToLeft: (descriptor & 0x10) != 0,
            mapFirst,
            mapLength,
            mapBits,
            mapOffset,
            mapOffset + mapBytes
        );
    }

    // The colour of each of the 256 indices a pixel can hold: the index i reads the entry i - MapFirst, and an index
    // outside the map is opaque black. Only the entries an 8-bit index reaches are read.
    internal uint[] ReadPalette(IByteSource source)
    {
        var palette = new uint[256];
        Array.Fill(palette, OpaqueBlack);
        int count = Math.Min(MapLength, palette.Length - MapFirst);
        if (count <= 0)
            return palette;
        int size = (MapBits + 7) / 8;
        Span<byte> entries = stackalloc byte[256 * 4];
        entries = entries[..(count * size)];
        if (source.ReadAt(MapOffset, entries) < entries.Length)
            throw new MalformedFileException("The source ended before the length it reports.");
        for (int e = 0; e < count; e++)
        {
            ReadOnlySpan<byte> entry = entries.Slice(e * size, size);
            palette[MapFirst + e] = MapBits switch
            {
                24 => Bgr(entry) | OpaqueBlack,
                32 => Bgr(entry) | (Opaque ? OpaqueBlack : (uint)entry[3] << 24),
                _ => Widen(entry[0] | (entry[1] << 8)),
            };
        }
        return palette;
    }

    // True when the version 2 footer leads to an extension area whose attributes type is 0, 1 or 2: no alpha, or
    // alpha that holds nothing. A file with no footer or no extension area says nothing, and its alpha is kept.
    internal static bool AlphaHoldsNothing(IByteSource source)
    {
        long footerAt = source.Length - FooterBytes;
        if (footerAt < Bytes)
            return false;
        Span<byte> footer = stackalloc byte[FooterBytes];
        if (source.ReadAt(footerAt, footer) < FooterBytes)
            throw new MalformedFileException("The source ended before the length it reports.");
        if (!footer[8..].SequenceEqual("TRUEVISION-XFILE.\0"u8))
            return false;
        long attributesAt = BinaryPrimitives.ReadUInt32LittleEndian(footer) + AttributesAt;
        if (attributesAt < Bytes + AttributesAt || attributesAt >= footerAt)
            return false;
        Span<byte> attributes = stackalloc byte[1];
        if (source.ReadAt(attributesAt, attributes) < 1)
            throw new MalformedFileException("The source ended before the length it reports.");
        return attributes[0] <= 2;
    }

    // Converts count stored pixels to the delivered format, left to right.
    internal void Convert(ReadOnlySpan<byte> stored, Span<byte> output, int count)
    {
        switch (Content)
        {
            case TgaContent.Gray:
                stored[..(count * PixelBytes)].CopyTo(output);
                if (Bits == 16 && Opaque)
                {
                    for (int i = 0; i < count; i++)
                        output[(i * 2) + 1] = 0xFF;
                }
                break;
            case TgaContent.Mapped:
                for (int i = 0; i < count; i++)
                    BinaryPrimitives.WriteUInt32LittleEndian(output[(i * 4)..], Palette[stored[i]]);
                break;
            case TgaContent.Color when Bits == 32:
                stored[..(count * 4)].CopyTo(output);
                if (Opaque)
                {
                    for (int i = 0; i < count; i++)
                        output[(i * 4) + 3] = 0xFF;
                }
                break;
            case TgaContent.Color when Bits == 24:
                stored = stored[..(count * 3)];
                output = output[..(count * 4)];
                for (int i = 0; i < count; i++)
                {
                    output[i * 4] = stored[i * 3];
                    output[(i * 4) + 1] = stored[(i * 3) + 1];
                    output[(i * 4) + 2] = stored[(i * 3) + 2];
                    output[(i * 4) + 3] = 0xFF;
                }
                break;
            default:
                for (int i = 0; i < count; i++)
                {
                    uint color = Widen(stored[i * 2] | (stored[(i * 2) + 1] << 8));
                    BinaryPrimitives.WriteUInt32LittleEndian(output[(i * 4)..], color);
                }
                break;
        }
    }

    private static uint Bgr(ReadOnlySpan<byte> entry) => entry[0] | ((uint)entry[1] << 8) | ((uint)entry[2] << 16);

    // A 15 or 16-bit colour: five bits a channel with red on top, opaque, the sixteenth bit ignored. A channel v
    // widens to v * 255 / 31 rounded down, as stb_image widens it, and not by bit replication.
    private static uint Widen(int word)
    {
        uint red = (uint)(((word >> 10) & 31) * 255 / 31);
        uint green = (uint)(((word >> 5) & 31) * 255 / 31);
        uint blue = (uint)((word & 31) * 255 / 31);
        return blue | (green << 8) | (red << 16) | OpaqueBlack;
    }
}
