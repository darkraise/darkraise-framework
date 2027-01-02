using System.Buffers.Binary;
using System.Numerics;

namespace Darkraise.Imaging.Codecs.Bmp;

internal enum BmpEncoding
{
    Uncompressed,
    Rle8,
    Rle4,
    Rle24,
    Png,
    Jpeg,
}

// Palette holds 256 entries as B | G << 8 | R << 16 | A << 24 for an image of 8 bits or fewer, and is empty otherwise.
// ProfileOffset and ProfileLength are the file range of an embedded ICC profile, wholly inside the file, or 0 and 0.
// PayloadLength is the header's image size for a PNG or JPEG payload, the rest of the file where the field is 0 or
// missing, and 0 for every other encoding; it may reach past the end of the file.
internal readonly record struct BmpHeader(
    int Width,
    int Height,
    int BitCount,
    bool TopDown,
    BmpEncoding Encoding,
    long PixelOffset,
    uint[] Palette,
    Masks Masks,
    long ProfileOffset,
    long ProfileLength,
    long PayloadLength
)
{
    internal bool HoldsPayload => Encoding is BmpEncoding.Png or BmpEncoding.Jpeg;
}

internal readonly record struct Masks(MaskChannel Red, MaskChannel Green, MaskChannel Blue, MaskChannel Alpha)
{
    // Whether a 32-bit value holds the bytes of a Bgra8 pixel, its alpha perhaps absent.
    internal bool AreBgra => Blue.IsByteAt(0) && Green.IsByteAt(8) && Red.IsByteAt(16) && (Alpha.IsEmpty || Alpha.IsByteAt(24));
}

// One colour mask: a channel narrower than 8 bits widens by bit replication through a table, a wider one
// keeps its top 8 bits.
internal sealed class MaskChannel
{
    internal static readonly MaskChannel Empty = new(0);

    private readonly int _shift;
    private readonly int _bits;
    private readonly uint _valueMask;
    private readonly byte[]? _widen;

    internal MaskChannel(uint mask)
    {
        if (mask == 0)
            return;
        _shift = BitOperations.TrailingZeroCount(mask);
        _bits = 32 - BitOperations.LeadingZeroCount(mask >> _shift);
        _valueMask = _bits >= 32 ? uint.MaxValue : (1u << _bits) - 1;
        if (_bits < 8)
        {
            _widen = new byte[1 << _bits];
            for (int v = 0; v < _widen.Length; v++)
                _widen[v] = Replicate(v, _bits);
        }
    }

    internal bool IsEmpty => _bits == 0;

    internal int Bits => _bits;

    internal bool IsByteAt(int shift) => _bits == 8 && _shift == shift;

    internal byte Extract(uint value)
    {
        if (_bits == 0)
            return 0;
        uint v = (value >> _shift) & _valueMask;
        return _widen is { } table ? table[v] : (byte)(v >> (_bits - 8));
    }

    private static byte Replicate(int value, int bits)
    {
        int result = 0;
        int filled = 0;
        while (filled < 8)
        {
            result = (result << bits) | value;
            filled += bits;
        }
        return (byte)(result >> (filled - 8));
    }
}

// Reads the file header, the info header of any supported size, the colour masks and the palette.
internal static class BmpHeaderReader
{
    private const int FileHeaderBytes = 14;
    private const int MaskOffset = FileHeaderBytes + 40;
    private const uint BiRgb = 0;
    private const uint BiRle8 = 1;
    private const uint BiRle4 = 2;
    private const uint BiBitfields = 3;
    private const uint Os2Rle24 = 4;
    private const uint BiJpeg = 4;
    private const uint BiPng = 5;
    private const uint BiAlphaBitfields = 6;
    private const uint OpaqueBlack = 0xFF000000u;
    private const uint ProfileEmbedded = 0x4D424544;

    // file is the start of the file: everything up to the end of the palette, or all of it when shorter.
    // sourceLength is the whole file's length.
    internal static BmpHeader Parse(ReadOnlySpan<byte> file, long sourceLength, DecodeLimits limits)
    {
        if (file.Length < FileHeaderBytes + 12 || file[0] != (byte)'B' || file[1] != (byte)'M')
            throw new MalformedFileException("Not a BMP file: the BM signature is missing.");
        uint pixelOffset = ReadU32(file, 10);
        uint declaredSize = ReadU32(file, FileHeaderBytes);
        if (declaredSize is not (12 or (>= 16 and <= 64) or 108 or 124))
            throw new MalformedFileException($"The BMP header size {declaredSize} is not supported.");
        int headerSize = (int)declaredSize;
        if (file.Length < FileHeaderBytes + headerSize)
            throw new MalformedFileException("The BMP header is truncated.");
        ReadOnlySpan<byte> info = file.Slice(FileHeaderBytes, headerSize);

        int width;
        int height;
        int planes;
        int bitCount;
        bool topDown = false;
        uint compression = BiRgb;
        uint colorsUsed = 0;
        uint imageSize = 0;
        if (headerSize == 12)
        {
            width = BinaryPrimitives.ReadUInt16LittleEndian(info[4..]);
            height = BinaryPrimitives.ReadUInt16LittleEndian(info[6..]);
            planes = BinaryPrimitives.ReadUInt16LittleEndian(info[8..]);
            bitCount = BinaryPrimitives.ReadUInt16LittleEndian(info[10..]);
        }
        else
        {
            width = BinaryPrimitives.ReadInt32LittleEndian(info[4..]);
            int rawHeight = BinaryPrimitives.ReadInt32LittleEndian(info[8..]);
            if (rawHeight == int.MinValue)
                throw new MalformedFileException("The BMP declares an invalid height.");
            topDown = rawHeight < 0;
            height = Math.Abs(rawHeight);
            planes = BinaryPrimitives.ReadUInt16LittleEndian(info[12..]);
            bitCount = BinaryPrimitives.ReadUInt16LittleEndian(info[14..]);
            compression = FieldOrZero(info, 16);
            imageSize = FieldOrZero(info, 20);
            colorsUsed = FieldOrZero(info, 32);
        }
        if (width <= 0 || height <= 0)
            throw new MalformedFileException($"The BMP declares an invalid size {width}x{height}.");
        if (planes != 1)
            throw new MalformedFileException($"The BMP declares {planes} colour planes; a BMP has one.");
        BmpEncoding encoding = Classify(bitCount, compression, out int storedMasks);
        if (encoding != BmpEncoding.Uncompressed && topDown)
            throw new MalformedFileException("A top-down BMP cannot be compressed.");
        limits.CheckImage(width, height);

        Masks masks = ReadMasks(file, headerSize, bitCount, storedMasks, out int maskBytesAfterHeader);
        int pixelArea = FileHeaderBytes + headerSize + maskBytesAfterHeader;
        if (pixelOffset < pixelArea)
            throw new MalformedFileException("The BMP pixel data starts inside the header.");
        if (pixelOffset > sourceLength)
            throw new MalformedFileException("The BMP pixel data starts past the end of the file.");
        bool holdsPayload = encoding is BmpEncoding.Png or BmpEncoding.Jpeg;
        uint[] palette =
            bitCount <= 8 && !holdsPayload
                ? ReadPalette(file, pixelArea, headerSize == 12 ? 3 : 4, bitCount, colorsUsed, pixelOffset)
                : [];
        long payloadLength =
            !holdsPayload ? 0
            : imageSize != 0 ? imageSize
            : sourceLength - pixelOffset;
        (long profileOffset, long profileLength) = headerSize == 124 ? EmbeddedProfile(info, sourceLength) : default;
        return new BmpHeader(
            width,
            height,
            bitCount,
            topDown,
            encoding,
            pixelOffset,
            palette,
            masks,
            profileOffset,
            profileLength,
            payloadLength
        );
    }

    // bV5ProfileData counts from the start of the info header. A linked profile, an empty one and one whose bytes
    // are not all inside the file are not reported.
    private static (long Offset, long Length) EmbeddedProfile(ReadOnlySpan<byte> info, long sourceLength)
    {
        if (ReadU32(info, 56) != ProfileEmbedded)
            return default;
        long offset = FileHeaderBytes + (long)ReadU32(info, 112);
        long length = ReadU32(info, 116);
        return length == 0 || offset + length > sourceLength ? default : (offset, length);
    }

    // One table for every header size. storedMasks is the count of masks the compression stores: 3 for
    // BI_BITFIELDS, 4 for BI_ALPHABITFIELDS, 0 otherwise.
    private static BmpEncoding Classify(int bitCount, uint compression, out int storedMasks)
    {
        storedMasks = 0;
        if (bitCount == 64)
            throw new UnsupportedFormatException("A BMP of 64 bits per pixel is not supported.");
        switch (compression)
        {
            case BiRgb when bitCount is 1 or 2 or 4 or 8 or 16 or 24 or 32:
                return BmpEncoding.Uncompressed;
            case BiRle8 when bitCount == 8:
                return BmpEncoding.Rle8;
            case BiRle4 when bitCount == 4:
                return BmpEncoding.Rle4;
            case BiBitfields when bitCount == 1:
                throw new UnsupportedFormatException("A BMP with OS/2 Huffman 1D compression is not supported.");
            case BiBitfields when bitCount is 16 or 32:
                storedMasks = 3;
                return BmpEncoding.Uncompressed;
            case Os2Rle24 when bitCount == 24:
                return BmpEncoding.Rle24;
            case BiJpeg when bitCount == 0:
                return BmpEncoding.Jpeg;
            case BiPng when bitCount == 0:
                return BmpEncoding.Png;
            case BiAlphaBitfields when bitCount is 16 or 32:
                storedMasks = 4;
                return BmpEncoding.Uncompressed;
            default:
                throw new MalformedFileException(
                    $"The BMP combination of compression {compression} and {bitCount} bits is not supported."
                );
        }
    }

    // The masks are header fields from header byte 40 on. A 40-byte header's masks follow it instead, and those
    // bytes then belong to neither the palette nor the pixel data; any other header too short to hold the masks its
    // compression stores is refused. A zero mask is a channel that reads 0, or for alpha an opaque image.
    private static Masks ReadMasks(
        ReadOnlySpan<byte> file,
        int headerSize,
        int bitCount,
        int storedMasks,
        out int bytesAfterHeader
    )
    {
        bytesAfterHeader = 0;
        if (storedMasks == 0)
        {
            return bitCount == 16
                ? new Masks(new MaskChannel(0x7C00), new MaskChannel(0x03E0), new MaskChannel(0x001F), MaskChannel.Empty)
                : new Masks(new MaskChannel(0xFF0000), new MaskChannel(0x00FF00), new MaskChannel(0x0000FF), MaskChannel.Empty);
        }

        if (headerSize == 40)
        {
            bytesAfterHeader = storedMasks * 4;
            if (file.Length < MaskOffset + bytesAfterHeader)
                throw new MalformedFileException("The BMP colour masks are truncated.");
        }
        else if ((headerSize - 40) / 4 < storedMasks)
        {
            throw new MalformedFileException(
                $"The BMP header of {headerSize} bytes cannot hold the {storedMasks} colour masks its compression stores."
            );
        }
        uint red = ReadU32(file, MaskOffset);
        uint green = ReadU32(file, MaskOffset + 4);
        uint blue = ReadU32(file, MaskOffset + 8);
        // BI_BITFIELDS has an alpha mask only in a 56, 108 or 124-byte header: the other sizes keep other fields there.
        bool hasAlpha = storedMasks == 4 || headerSize is 56 or 108 or 124;
        uint alpha = hasAlpha ? ReadU32(file, MaskOffset + 12) : 0;

        uint outside = bitCount == 16 ? 0xFFFF0000u : 0;
        uint seen = 0;
        foreach (uint mask in (ReadOnlySpan<uint>)[red, green, blue, alpha])
        {
            uint run = mask == 0 ? 0 : mask >> BitOperations.TrailingZeroCount(mask);
            if ((run & unchecked(run + 1)) != 0 || (mask & seen) != 0 || (mask & outside) != 0)
                throw new MalformedFileException($"The BMP colour mask 0x{mask:X8} is not one run of bits of its own.");
            seen |= mask;
        }
        return new Masks(Channel(red), Channel(green), Channel(blue), Channel(alpha));
    }

    private static MaskChannel Channel(uint mask) => mask == 0 ? MaskChannel.Empty : new MaskChannel(mask);

    // colorsUsed 0 or above 2^bits means 2^bits entries; an entry at or past the pixel offset is not read, and an
    // entry not read is opaque black.
    private static uint[] ReadPalette(
        ReadOnlySpan<byte> file,
        int start,
        int entrySize,
        int bitCount,
        uint colorsUsed,
        uint pixelOffset
    )
    {
        long end = Math.Min(pixelOffset, (uint)file.Length);
        int fits = end > start ? (int)((end - start) / entrySize) : 0;
        int full = 1 << bitCount;
        int declared = colorsUsed == 0 || colorsUsed > full ? full : (int)colorsUsed;
        int count = Math.Min(declared, fits);
        var palette = new uint[256];
        Array.Fill(palette, OpaqueBlack);
        for (int i = 0; i < count; i++)
        {
            int o = start + (i * entrySize);
            palette[i] = file[o] | ((uint)file[o + 1] << 8) | ((uint)file[o + 2] << 16) | OpaqueBlack;
        }
        return palette;
    }

    private static uint FieldOrZero(ReadOnlySpan<byte> info, int offset) =>
        offset + 4 <= info.Length ? BinaryPrimitives.ReadUInt32LittleEndian(info[offset..]) : 0;

    private static uint ReadU32(ReadOnlySpan<byte> file, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(file[offset..]);
}
