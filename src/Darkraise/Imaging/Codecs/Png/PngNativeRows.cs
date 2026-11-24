using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Png;

// Unpacks one unfiltered scanline into the PNG's native pixel format: low-bit gray scaled to 8 bits, 16-bit samples
// in host byte order, a palette expanded to RGB(A), and a tRNS colour key turned into an alpha channel. A keyed
// gray pixel of 8 bits or fewer becomes gray 0, alpha 0; keyed 16-bit gray and RGB keep their colour with alpha 0.
// The key is compared at the stored depth, before any scaling.
internal sealed class PngNativeRows
{
    private readonly PngHeader _header;
    private readonly byte[]? _palette;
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
                        destination[2 * x] = 0;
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
