using System.Buffers.Binary;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Png;

// Unpacks one unfiltered scanline into straight BGRA. Every 16-bit image becomes Bgra16, plain 16-bit grey
// included, which WIC alone reduced to 8 bits; everything else becomes Bgra8. Samples arrive big-endian
// and leave little-endian.
internal sealed class PngRowConverter
{
    private readonly PngHeader _header;
    private readonly uint[]? _palette;
    private readonly int _keyGray = -1;
    private readonly int _keyRed = -1;
    private readonly int _keyGreen = -1;
    private readonly int _keyBlue = -1;

    public PngRowConverter(PngHeader header, byte[]? palette, byte[]? transparency)
    {
        _header = header;
        OutputFormat = header.BitDepth == 16 ? TileFormat.Bgra16 : TileFormat.Bgra8;
        if (header.ColorType == PngColorType.Palette)
        {
            _palette = BuildPalette(palette ?? [], transparency);
        }
        else if (header.ColorType == PngColorType.Gray && transparency is { Length: >= 2 })
        {
            _keyGray = BinaryPrimitives.ReadUInt16BigEndian(transparency);
        }
        else if (header.ColorType == PngColorType.Rgb && transparency is { Length: >= 6 })
        {
            _keyRed = BinaryPrimitives.ReadUInt16BigEndian(transparency);
            _keyGreen = BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(2));
            _keyBlue = BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(4));
        }
    }

    public TileFormat OutputFormat { get; }

    public void Convert(ReadOnlySpan<byte> row, int width, Span<byte> destination)
    {
        int needed = _header.RowBytes(width);
        if (row.Length < needed)
            throw new ArgumentException($"The row has {row.Length} bytes; {width} pixels need {needed}.", nameof(row));
        long written = (long)width * OutputFormat.BytesPerPixel;
        if (destination.Length < written)
            throw new ArgumentException(
                $"The destination has {destination.Length} bytes; {width} pixels need {written}.",
                nameof(destination)
            );
        int depth = _header.BitDepth;
        switch (_header.ColorType)
        {
            case PngColorType.Gray when depth < 8:
                LowBitGray(row, width, depth, destination);
                break;
            case PngColorType.Gray when depth == 8:
                for (int x = 0; x < width; x++)
                {
                    byte v = row[x];
                    if (v == _keyGray)
                        Put8(destination, x, 0, 0, 0, 0);
                    else
                        Put8(destination, x, v, v, v, 255);
                }
                break;
            case PngColorType.Gray:
                for (int x = 0; x < width; x++)
                {
                    int v = Read16(row, x);
                    Put16(destination, x, v, v, v, v == _keyGray ? 0 : 0xFFFF);
                }
                break;
            case PngColorType.Rgb when depth == 8:
                for (int x = 0; x < width; x++)
                {
                    byte r = row[3 * x],
                        g = row[(3 * x) + 1],
                        b = row[(3 * x) + 2];
                    Put8(destination, x, b, g, r, r == _keyRed && g == _keyGreen && b == _keyBlue ? 0 : 255);
                }
                break;
            case PngColorType.Rgb:
                for (int x = 0; x < width; x++)
                {
                    int r = Read16(row, 3 * x),
                        g = Read16(row, (3 * x) + 1),
                        b = Read16(row, (3 * x) + 2);
                    Put16(destination, x, b, g, r, r == _keyRed && g == _keyGreen && b == _keyBlue ? 0 : 0xFFFF);
                }
                break;
            case PngColorType.Palette:
                PaletteRow(row, width, depth, destination);
                break;
            case PngColorType.GrayAlpha when depth == 8:
                for (int x = 0; x < width; x++)
                {
                    byte v = row[2 * x];
                    Put8(destination, x, v, v, v, row[(2 * x) + 1]);
                }
                break;
            case PngColorType.GrayAlpha:
                for (int x = 0; x < width; x++)
                {
                    int v = Read16(row, 2 * x);
                    Put16(destination, x, v, v, v, Read16(row, (2 * x) + 1));
                }
                break;
            case PngColorType.Rgba when depth == 8:
                for (int x = 0; x < width; x++)
                    Put8(destination, x, row[(4 * x) + 2], row[(4 * x) + 1], row[4 * x], row[(4 * x) + 3]);
                break;
            default:
                for (int x = 0; x < width; x++)
                {
                    Put16(
                        destination,
                        x,
                        Read16(row, (4 * x) + 2),
                        Read16(row, (4 * x) + 1),
                        Read16(row, 4 * x),
                        Read16(row, (4 * x) + 3)
                    );
                }
                break;
        }
    }

    private void LowBitGray(ReadOnlySpan<byte> row, int width, int depth, Span<byte> destination)
    {
        int scale = depth switch
        {
            1 => 255,
            2 => 85,
            _ => 17,
        };
        for (int x = 0; x < width; x++)
        {
            int sample = Sample(row, x, depth);
            byte v = (byte)(sample * scale);
            if (sample == _keyGray)
                Put8(destination, x, 0, 0, 0, 0);
            else
                Put8(destination, x, v, v, v, 255);
        }
    }

    private void PaletteRow(ReadOnlySpan<byte> row, int width, int depth, Span<byte> destination)
    {
        var palette = _palette!;
        for (int x = 0; x < width; x++)
        {
            int index = depth == 8 ? row[x] : Sample(row, x, depth);
            BinaryPrimitives.WriteUInt32LittleEndian(destination[(x * 4)..], palette[index]);
        }
    }

    // B | G << 8 | R << 16 | A << 24, so a little-endian write lays out B, G, R, A. An index past the palette
    // reads as opaque black, and tRNS supplies alpha for the entries it covers.
    private static uint[] BuildPalette(byte[] palette, byte[]? transparency)
    {
        var table = new uint[256];
        Array.Fill(table, 0xFF000000u);
        int entries = palette.Length / 3;
        for (int i = 0; i < entries; i++)
        {
            uint alpha = transparency is not null && i < transparency.Length ? transparency[i] : 255u;
            table[i] = palette[(i * 3) + 2] | ((uint)palette[(i * 3) + 1] << 8) | ((uint)palette[i * 3] << 16) | (alpha << 24);
        }
        return table;
    }

    private static int Sample(ReadOnlySpan<byte> row, int x, int depth)
    {
        int perByte = 8 / depth;
        int shift = 8 - (depth * ((x % perByte) + 1));
        return (row[x / perByte] >> shift) & ((1 << depth) - 1);
    }

    private static int Read16(ReadOnlySpan<byte> row, int sample) => BinaryPrimitives.ReadUInt16BigEndian(row[(sample * 2)..]);

    private static void Put8(Span<byte> destination, int x, byte b, byte g, byte r, int a)
    {
        int o = x * 4;
        destination[o] = b;
        destination[o + 1] = g;
        destination[o + 2] = r;
        destination[o + 3] = (byte)a;
    }

    private static void Put16(Span<byte> destination, int x, int b, int g, int r, int a)
    {
        var pixel = destination.Slice(x * 8, 8);
        BinaryPrimitives.WriteUInt16LittleEndian(pixel, (ushort)b);
        BinaryPrimitives.WriteUInt16LittleEndian(pixel[2..], (ushort)g);
        BinaryPrimitives.WriteUInt16LittleEndian(pixel[4..], (ushort)r);
        BinaryPrimitives.WriteUInt16LittleEndian(pixel[6..], (ushort)a);
    }
}
