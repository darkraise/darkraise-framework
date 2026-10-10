using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Bmp;

// Decodes a .bmp file into a sink as straight Bgra8. The channel rules follow what WIC does with the same
// files: a channel narrower than 8 bits widens by bit replication, 32-bit BI_RGB ignores the fourth byte,
// alpha counts only for the 32-bit BI_BITFIELDS B-G-R-A 8-8-8-8 layout with a 108 or 124-byte header, and a
// pixel nothing paints (an index past the palette, an RLE gap) is opaque black.
internal static class BmpDecoder
{
    private const int FileHeaderBytes = 14;
    private const int MaskOffset = FileHeaderBytes + 40;
    private const uint BiRgb = 0;
    private const uint BiRle8 = 1;
    private const uint BiRle4 = 2;
    private const uint BiBitfields = 3;
    private const int BandRows = TileFormat.TileSize;
    private const uint OpaqueBlack = 0xFF000000u;

    public static void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ct.ThrowIfCancellationRequested();
        if (file.Length < FileHeaderBytes + 12 || file[0] != (byte)'B' || file[1] != (byte)'M')
            throw new MalformedFileException("Not a BMP file: the BM signature is missing.");
        uint pixelOffset = ReadU32(file, 10);
        uint headerSize = ReadU32(file, FileHeaderBytes);
        if (headerSize is not (12 or 40 or 52 or 56 or 108 or 124))
            throw new MalformedFileException($"The BMP header size {headerSize} is not supported.");
        if (file.Length < FileHeaderBytes + headerSize)
            throw new MalformedFileException("The BMP header is truncated.");

        const int h = FileHeaderBytes;
        int width;
        int height;
        int bitCount;
        bool topDown = false;
        uint compression = BiRgb;
        uint colorsUsed = 0;
        if (headerSize == 12)
        {
            width = BinaryPrimitives.ReadUInt16LittleEndian(file[(h + 4)..]);
            height = BinaryPrimitives.ReadUInt16LittleEndian(file[(h + 6)..]);
            bitCount = BinaryPrimitives.ReadUInt16LittleEndian(file[(h + 10)..]);
            if (bitCount is not (1 or 4 or 8 or 24))
                throw new MalformedFileException($"A BMP core header cannot have {bitCount} bits per pixel.");
        }
        else
        {
            width = BinaryPrimitives.ReadInt32LittleEndian(file[(h + 4)..]);
            int rawHeight = BinaryPrimitives.ReadInt32LittleEndian(file[(h + 8)..]);
            if (rawHeight == int.MinValue)
                throw new MalformedFileException("The BMP declares an invalid height.");
            topDown = rawHeight < 0;
            height = Math.Abs(rawHeight);
            bitCount = BinaryPrimitives.ReadUInt16LittleEndian(file[(h + 14)..]);
            compression = ReadU32(file, h + 16);
            colorsUsed = ReadU32(file, h + 32);
        }
        if (width <= 0 || height <= 0)
            throw new MalformedFileException($"The BMP declares an invalid size {width}x{height}.");

        bool valid = compression switch
        {
            BiRgb => bitCount is 1 or 4 or 8 or 16 or 24 or 32,
            BiRle8 => bitCount == 8 && !topDown,
            BiRle4 => bitCount == 4 && !topDown,
            BiBitfields => bitCount is 16 or 32,
            _ => false,
        };
        if (!valid)
            throw new MalformedFileException(
                $"The BMP combination of compression {compression} and {bitCount} bits is not supported."
            );

        uint redMask;
        uint greenMask;
        uint blueMask;
        uint alphaMask = 0;
        if (compression == BiBitfields)
        {
            if (file.Length < MaskOffset + 12)
                throw new MalformedFileException("The BMP colour masks are truncated.");
            redMask = ReadU32(file, MaskOffset);
            greenMask = ReadU32(file, MaskOffset + 4);
            blueMask = ReadU32(file, MaskOffset + 8);
            if (
                headerSize >= 108
                && bitCount == 32
                && (redMask, greenMask, blueMask) == (0xFF0000u, 0x00FF00u, 0x0000FFu)
                && ReadU32(file, MaskOffset + 12) == 0xFF000000u
            )
                alphaMask = 0xFF000000u;
        }
        else if (bitCount == 16)
        {
            (redMask, greenMask, blueMask) = (0x7C00, 0x03E0, 0x001F);
        }
        else
        {
            (redMask, greenMask, blueMask) = (0xFF0000, 0x00FF00, 0x0000FF);
        }

        uint[] palette = bitCount <= 8 ? ReadPalette(file, (int)headerSize, bitCount, colorsUsed, pixelOffset) : [];
        if (pixelOffset > (uint)file.Length)
            throw new MalformedFileException("The BMP pixel data starts past the end of the file.");

        if (compression is BiRle8 or BiRle4)
        {
            sink.Begin(new SizeI(width, height), TileFormat.Bgra8);
            DecodeRle(file[(int)pixelOffset..], width, height, compression == BiRle4, palette, sink);
            return;
        }

        long stride = (((long)width * bitCount) + 31) / 32 * 4;
        long needed = (stride * (height - 1)) + (((long)width * bitCount) + 7) / 8;
        if (needed > file.Length - pixelOffset)
            throw new MalformedFileException("The BMP pixel data is truncated.");

        sink.Begin(new SizeI(width, height), TileFormat.Bgra8);
        var masks = new Masks(
            new MaskChannel(redMask),
            new MaskChannel(greenMask),
            new MaskChannel(blueMask),
            new MaskChannel(alphaMask)
        );
        DecodeRows(file[(int)pixelOffset..], width, height, bitCount, (int)stride, topDown, palette, masks, sink, ct);
    }

    private static uint[] ReadPalette(ReadOnlySpan<byte> file, int headerSize, int bitCount, uint colorsUsed, uint pixelOffset)
    {
        int entrySize = headerSize == 12 ? 3 : 4;
        int start = FileHeaderBytes + headerSize;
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

    private static void DecodeRows(
        ReadOnlySpan<byte> pixels,
        int width,
        int height,
        int bitCount,
        int stride,
        bool topDown,
        uint[] palette,
        Masks masks,
        IRasterSink sink,
        CancellationToken ct
    )
    {
        int outStride = width * 4;
        byte[] band = ArrayPool<byte>.Shared.Rent(outStride * Math.Min(BandRows, height));
        try
        {
            for (int bandY = 0; bandY < height; bandY += BandRows)
            {
                ct.ThrowIfCancellationRequested();
                int rows = Math.Min(BandRows, height - bandY);
                for (int r = 0; r < rows; r++)
                {
                    int y = bandY + r;
                    int sourceRow = topDown ? y : height - 1 - y;
                    var source = pixels.Slice(sourceRow * stride);
                    DecodeRow(source, width, bitCount, palette, masks, band.AsSpan(r * outStride, outStride));
                }
                sink.WriteRows(bandY, rows, band.AsSpan(0, rows * outStride), outStride);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(band);
        }
    }

    private static void DecodeRow(
        ReadOnlySpan<byte> source,
        int width,
        int bitCount,
        uint[] palette,
        Masks masks,
        Span<byte> destination
    )
    {
        switch (bitCount)
        {
            case 1:
            case 4:
            case 8:
                int perByte = 8 / bitCount;
                int mask = (1 << bitCount) - 1;
                for (int x = 0; x < width; x++)
                {
                    int shift = 8 - (bitCount * ((x % perByte) + 1));
                    int index = (source[x / perByte] >> shift) & mask;
                    BinaryPrimitives.WriteUInt32LittleEndian(destination[(x * 4)..], palette[index]);
                }
                break;
            case 24:
                for (int x = 0; x < width; x++)
                {
                    destination[x * 4] = source[x * 3];
                    destination[(x * 4) + 1] = source[(x * 3) + 1];
                    destination[(x * 4) + 2] = source[(x * 3) + 2];
                    destination[(x * 4) + 3] = 255;
                }
                break;
            default:
                int bytes = bitCount / 8;
                for (int x = 0; x < width; x++)
                {
                    uint value =
                        bytes == 2
                            ? BinaryPrimitives.ReadUInt16LittleEndian(source[(x * 2)..])
                            : BinaryPrimitives.ReadUInt32LittleEndian(source[(x * 4)..]);
                    destination[x * 4] = masks.Blue.Extract(value);
                    destination[(x * 4) + 1] = masks.Green.Extract(value);
                    destination[(x * 4) + 2] = masks.Red.Extract(value);
                    destination[(x * 4) + 3] = masks.Alpha.IsEmpty ? (byte)255 : masks.Alpha.Extract(value);
                }
                break;
        }
    }

    // RLE coordinates count rows from the bottom. Every byte starts as opaque black, so a delta jump or an
    // early end of line or bitmap leaves the skipped pixels black; a write outside the image is dropped, and a
    // stream that ends early stops where it ends.
    private static void DecodeRle(ReadOnlySpan<byte> data, int width, int height, bool rle4, uint[] palette, IRasterSink sink)
    {
        int stride = width * 4;
        byte[] image = new byte[checked(stride * height)];
        for (int i = 3; i < image.Length; i += 4)
            image[i] = 255;
        int x = 0;
        int y = 0;
        int pos = 0;
        while (pos + 1 < data.Length && y < height)
        {
            int count = data[pos];
            int value = data[pos + 1];
            pos += 2;
            if (count > 0)
            {
                for (int i = 0; i < count; i++)
                {
                    int index = rle4 ? ((i & 1) == 0 ? value >> 4 : value & 0x0F) : value;
                    Put(image, width, height, x++, y, palette[index]);
                }
                continue;
            }
            switch (value)
            {
                case 0:
                    x = 0;
                    y++;
                    break;
                case 1:
                    pos = data.Length;
                    break;
                case 2:
                    if (pos + 1 >= data.Length)
                    {
                        pos = data.Length;
                        break;
                    }
                    x += data[pos];
                    y += data[pos + 1];
                    pos += 2;
                    break;
                default:
                    int bytes = rle4 ? (value + 1) / 2 : value;
                    if (pos + bytes > data.Length)
                    {
                        pos = data.Length;
                        break;
                    }
                    for (int i = 0; i < value; i++)
                    {
                        int b = data[pos + (rle4 ? i / 2 : i)];
                        int index = rle4 ? ((i & 1) == 0 ? b >> 4 : b & 0x0F) : b;
                        Put(image, width, height, x++, y, palette[index]);
                    }
                    pos += bytes + (bytes & 1);
                    break;
            }
        }
        sink.WriteRows(0, height, image, stride);
    }

    private static void Put(byte[] image, int width, int height, int x, int y, uint color)
    {
        if (x < 0 || x >= width || y < 0 || y >= height)
            return;
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan((((height - 1 - y) * width) + x) * 4), color);
    }

    private static uint ReadU32(ReadOnlySpan<byte> file, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(file[offset..]);

    private readonly record struct Masks(MaskChannel Red, MaskChannel Green, MaskChannel Blue, MaskChannel Alpha);

    // One colour mask: a channel narrower than 8 bits widens by bit replication through a table, a wider one
    // keeps its top 8 bits.
    private sealed class MaskChannel
    {
        private readonly int _shift;
        private readonly int _bits;
        private readonly uint _valueMask;
        private readonly byte[]? _widen;

        public MaskChannel(uint mask)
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

        public bool IsEmpty => _bits == 0;

        public byte Extract(uint value)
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
}
