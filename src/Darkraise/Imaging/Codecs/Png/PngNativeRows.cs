using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Png;

// Unpacks one unfiltered scanline into the PNG's native pixel format: low-bit gray scaled to 8 bits, 16-bit samples
// in host byte order, a palette expanded to RGB(A), and a tRNS colour key turned into an alpha channel. A keyed
// pixel keeps its colour with alpha 0 at every depth, as libpng gives it.
// The key is compared at the stored depth, before any scaling.
internal sealed class PngNativeRows
{
    private readonly PngHeader _header;
    private readonly byte[]? _palette;
    private readonly uint[]? _bgraPalette;
    private readonly int _keyGray = -1;
    private readonly int _keyRed = -1;
    private readonly int _keyGreen = -1;
    private readonly int _keyBlue = -1;
    private readonly int _paletteChannels;

    public PngNativeRows(PngHeader header, byte[]? palette, byte[]? transparency)
    {
        _header = header;
        Format = NativeFormat(header, transparency);
        switch (header.ColorType)
        {
            case PngColorType.Palette:
                _paletteChannels = Format.ChannelCount;
                _palette = BuildPalette(palette ?? [], transparency);
                _bgraPalette = BgraPalette(_palette);
                break;
            case PngColorType.Gray when transparency is { Length: >= 2 }:
                _keyGray = BinaryPrimitives.ReadUInt16BigEndian(transparency);
                break;
            case PngColorType.Rgb when transparency is { Length: >= 6 }:
                _keyRed = BinaryPrimitives.ReadUInt16BigEndian(transparency);
                _keyGreen = BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(2));
                _keyBlue = BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(4));
                break;
        }
    }

    public PixelFormat Format { get; }

    public static PixelFormat NativeFormat(PngHeader header, byte[]? transparency)
    {
        bool wide = header.BitDepth == 16;
        return header.ColorType switch
        {
            PngColorType.Palette => transparency is null ? PixelFormat.Rgb8 : PixelFormat.Rgba8,
            PngColorType.Gray when transparency is { Length: >= 2 } => wide ? PixelFormat.GrayAlpha16 : PixelFormat.GrayAlpha8,
            PngColorType.Gray => wide ? PixelFormat.Gray16 : PixelFormat.Gray8,
            PngColorType.Rgb when transparency is { Length: >= 6 } => wide ? PixelFormat.Rgba16 : PixelFormat.Rgba8,
            PngColorType.Rgb => wide ? PixelFormat.Rgb16 : PixelFormat.Rgb8,
            PngColorType.GrayAlpha => wide ? PixelFormat.GrayAlpha16 : PixelFormat.GrayAlpha8,
            _ => wide ? PixelFormat.Rgba16 : PixelFormat.Rgba8,
        };
    }

    public void Unpack(ReadOnlySpan<byte> row, int width, Span<byte> destination)
    {
        int depth = _header.BitDepth;
        switch (_header.ColorType)
        {
            case PngColorType.Gray when depth < 16:
                bool keyed = _keyGray >= 0;
                for (int x = 0; x < width; x++)
                {
                    int sample = depth == 8 ? row[x] : Sample(row, x, depth);
                    byte v = SampleDepth.ScaleToByte(sample, depth);
                    if (!keyed)
                    {
                        destination[x] = v;
                    }
                    else if (sample == _keyGray)
                    {
                        destination[2 * x] = v;
                        destination[(2 * x) + 1] = 0;
                    }
                    else
                    {
                        destination[2 * x] = v;
                        destination[(2 * x) + 1] = 255;
                    }
                }
                break;
            case PngColorType.Gray:
                for (int x = 0; x < width; x++)
                {
                    int v = Read16(row, x);
                    if (_keyGray < 0)
                    {
                        Put16(destination, x, v);
                    }
                    else
                    {
                        Put16(destination, 2 * x, v);
                        Put16(destination, (2 * x) + 1, v == _keyGray ? 0 : 0xFFFF);
                    }
                }
                break;
            case PngColorType.Rgb when _keyRed < 0:
                if (depth == 8)
                    row[..(3 * width)].CopyTo(destination);
                else
                    Swap16(row, 3 * width, destination);
                break;
            case PngColorType.Rgb:
                for (int x = 0; x < width; x++)
                {
                    int r = depth == 8 ? row[3 * x] : Read16(row, 3 * x);
                    int g = depth == 8 ? row[(3 * x) + 1] : Read16(row, (3 * x) + 1);
                    int b = depth == 8 ? row[(3 * x) + 2] : Read16(row, (3 * x) + 2);
                    bool transparent = r == _keyRed && g == _keyGreen && b == _keyBlue;
                    if (depth == 8)
                    {
                        destination[4 * x] = (byte)r;
                        destination[(4 * x) + 1] = (byte)g;
                        destination[(4 * x) + 2] = (byte)b;
                        destination[(4 * x) + 3] = transparent ? (byte)0 : (byte)255;
                    }
                    else
                    {
                        Put16(destination, 4 * x, r);
                        Put16(destination, (4 * x) + 1, g);
                        Put16(destination, (4 * x) + 2, b);
                        Put16(destination, (4 * x) + 3, transparent ? 0 : 0xFFFF);
                    }
                }
                break;
            case PngColorType.Palette:
                var palette = _palette!;
                int channels = _paletteChannels;
                for (int x = 0; x < width; x++)
                {
                    int index = depth == 8 ? row[x] : Sample(row, x, depth);
                    palette.AsSpan(index * 4, channels).CopyTo(destination[(x * channels)..]);
                }
                break;
            default:
                int samples = width * _header.Channels;
                if (depth == 8)
                    row[..samples].CopyTo(destination);
                else
                    Swap16(row, samples, destination);
                break;
        }
    }

    // Writes the row as straight Bgra8, or Bgra16 for a 16-bit PNG, in one pass: the transparency and palette rules
    // are Unpack's, so the result equals Unpack followed by a conversion to Bgra.
    public void UnpackBgra(ReadOnlySpan<byte> row, int width, Span<byte> destination)
    {
        int depth = _header.BitDepth;
        switch (_header.ColorType)
        {
            case PngColorType.Gray when depth < 16:
                for (int x = 0; x < width; x++)
                {
                    int sample = depth == 8 ? row[x] : Sample(row, x, depth);
                    byte v = SampleDepth.ScaleToByte(sample, depth);
                    if (sample == _keyGray)
                        Put8(destination, x, v, v, v, 0);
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
                var palette = _bgraPalette!;
                for (int x = 0; x < width; x++)
                {
                    int index = depth == 8 ? row[x] : Sample(row, x, depth);
                    BinaryPrimitives.WriteUInt32LittleEndian(destination[(x * 4)..], palette[index]);
                }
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
                    Put16(
                        destination,
                        x,
                        Read16(row, (4 * x) + 2),
                        Read16(row, (4 * x) + 1),
                        Read16(row, 4 * x),
                        Read16(row, (4 * x) + 3)
                    );
                break;
        }
    }

    // B | G << 8 | R << 16 | A << 24, so a little-endian write lays out B, G, R, A.
    private static uint[] BgraPalette(byte[] rgba)
    {
        var table = new uint[256];
        for (int i = 0; i < 256; i++)
            table[i] =
                rgba[(i * 4) + 2] | ((uint)rgba[(i * 4) + 1] << 8) | ((uint)rgba[i * 4] << 16) | ((uint)rgba[(i * 4) + 3] << 24);
        return table;
    }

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
        MemoryMarshal.Write(pixel, (ushort)b);
        MemoryMarshal.Write(pixel[2..], (ushort)g);
        MemoryMarshal.Write(pixel[4..], (ushort)r);
        MemoryMarshal.Write(pixel[6..], (ushort)a);
    }

    // R, G, B, A per entry. An index past the palette reads as opaque black, and tRNS supplies alpha for the entries
    // it covers.
    private static byte[] BuildPalette(byte[] palette, byte[]? transparency)
    {
        var table = new byte[256 * 4];
        for (int i = 0; i < 256; i++)
            table[(i * 4) + 3] = 255;
        int entries = palette.Length / 3;
        for (int i = 0; i < entries; i++)
        {
            table[i * 4] = palette[i * 3];
            table[(i * 4) + 1] = palette[(i * 3) + 1];
            table[(i * 4) + 2] = palette[(i * 3) + 2];
            if (transparency is not null && i < transparency.Length)
                table[(i * 4) + 3] = transparency[i];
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

    private static void Put16(Span<byte> destination, int sample, int value) =>
        MemoryMarshal.Write(destination[(sample * 2)..], (ushort)value);

    private static void Swap16(ReadOnlySpan<byte> row, int samples, Span<byte> destination)
    {
        for (int i = 0; i < samples; i++)
            Put16(destination, i, Read16(row, i));
    }
}
