using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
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
            DecodeRle(file[(int)pixelOffset..], width, height, compression == BiRle4, palette, sink, ct);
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

    // RLE coordinates count rows from the bottom, while the sink takes rows top-down, so a first pass over the
    // stream records where each band's commands start, and each band is then decoded alone: a stream of a few
    // bytes may legally cover the whole declared size, which is never buffered whole. Every pixel starts as
    // opaque black, so a delta jump or an early end of line or bitmap leaves the skipped pixels black; a write
    // outside the image is dropped, and a stream that ends early stops where it ends.
    private static void DecodeRle(
        ReadOnlySpan<byte> data,
        int width,
        int height,
        bool rle4,
        uint[] palette,
        IRasterSink sink,
        CancellationToken ct
    )
    {
        int bands = (height + BandRows - 1) / BandRows;
        var starts = new RleCursor[bands];
        var cursor = default(RleCursor);
        int next = bands - 1;
        do
        {
            while (next >= 0 && cursor.Y >= BandBottom(next, height))
                starts[next--] = cursor;
        } while (Step(data, ref cursor, rle4, palette, width, height, [], 0, 0));
        while (next >= 0)
            starts[next--] = cursor;

        int stride = width * 4;
        byte[] band = ArrayPool<byte>.Shared.Rent(stride * Math.Min(BandRows, height));
        try
        {
            for (int k = 0; k < bands; k++)
            {
                ct.ThrowIfCancellationRequested();
                int rows = Math.Min(BandRows, height - (k * BandRows));
                var pixels = band.AsSpan(0, rows * stride);
                MemoryMarshal.Cast<byte, uint>(pixels).Fill(OpaqueBlack);
                int bottom = BandBottom(k, height);
                int top = bottom + rows;
                var c = starts[k];
                while (c.Y < top && Step(data, ref c, rle4, palette, width, height, pixels, bottom, top)) { }
                sink.WriteRows(k * BandRows, rows, pixels, stride);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(band);
        }
    }

    // The lowest RLE row of the band that holds image rows [k * BandRows, k * BandRows + BandRows).
    private static int BandBottom(int k, int height) => height - Math.Min((k + 1) * BandRows, height);

    // Runs the command at the cursor, painting only RLE rows [bottom, top) into band; false once the stream or
    // the image has ended.
    private static bool Step(
        ReadOnlySpan<byte> data,
        ref RleCursor c,
        bool rle4,
        uint[] palette,
        int width,
        int height,
        Span<byte> band,
        int bottom,
        int top
    )
    {
        if (c.Pos + 1 >= data.Length || c.Y >= height)
            return false;
        int count = data[c.Pos];
        int value = data[c.Pos + 1];
        c.Pos += 2;
        bool painting = c.Y >= bottom && c.Y < top;
        if (count > 0)
        {
            if (painting)
            {
                for (int i = 0; i < count; i++)
                {
                    int index = rle4 ? ((i & 1) == 0 ? value >> 4 : value & 0x0F) : value;
                    Put(band, width, top, c.X + i, c.Y, palette[index]);
                }
            }
            c.X += count;
            return true;
        }
        switch (value)
        {
            case 0:
                c.X = 0;
                c.Y++;
                break;
            case 1:
                c.Pos = data.Length;
                break;
            case 2:
                if (c.Pos + 1 >= data.Length)
                {
                    c.Pos = data.Length;
                    break;
                }
                c.X += data[c.Pos];
                c.Y += data[c.Pos + 1];
                c.Pos += 2;
                break;
            default:
                int bytes = rle4 ? (value + 1) / 2 : value;
                if (c.Pos + bytes > data.Length)
                {
                    c.Pos = data.Length;
                    break;
                }
                if (painting)
                {
                    for (int i = 0; i < value; i++)
                    {
                        int b = data[c.Pos + (rle4 ? i / 2 : i)];
                        int index = rle4 ? ((i & 1) == 0 ? b >> 4 : b & 0x0F) : b;
                        Put(band, width, top, c.X + i, c.Y, palette[index]);
                    }
                }
                c.X += value;
                c.Pos += bytes + (bytes & 1);
                break;
        }
        return true;
    }

    private static void Put(Span<byte> band, int width, int top, int x, int y, uint color)
    {
        if (x < 0 || x >= width)
            return;
        BinaryPrimitives.WriteUInt32LittleEndian(band[((((top - 1 - y) * width) + x) * 4)..], color);
    }

    private static uint ReadU32(ReadOnlySpan<byte> file, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(file[offset..]);

    private struct RleCursor
    {
        public int Pos;
        public int X;
        public int Y;
    }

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
