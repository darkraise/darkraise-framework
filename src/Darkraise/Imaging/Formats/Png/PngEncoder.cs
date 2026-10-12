using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Png;

// Packed straight BGRA in; an RGBA PNG (colour type 6) at 8 or 16 bits per channel out, with no ancillary
// chunks. Deterministic: the same pixels always give the same bytes.
internal static class PngEncoder
{
    private const int IdatChunkBytes = 1024 * 1024;

    public static byte[] Encode(ReadOnlySpan<byte> pixels, SizeI size, TileFormat format)
    {
        if (format != TileFormat.Bgra8 && format != TileFormat.Bgra16)
            throw new ArgumentException($"PNG encodes Bgra8 or Bgra16, not {format}.", nameof(format));
        if (size.Width <= 0 || size.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(size), size, "A PNG holds at least one pixel.");
        int bpp = format.BytesPerPixel;
        long needed = (long)size.Width * size.Height * bpp;
        if (pixels.Length < needed)
            throw new ArgumentException(
                $"Pixel buffer too small for {size.Width}x{size.Height}: {pixels.Length} < {needed}.",
                nameof(pixels)
            );

        bool wide = format == TileFormat.Bgra16;
        int rowBytes = checked(size.Width * bpp);
        byte[] rgba = new byte[rowBytes];
        byte[] previous = new byte[rowBytes];
        byte[] filtered = new byte[rowBytes + 1];
        byte[] scratch = new byte[rowBytes];
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (int y = 0; y < size.Height; y++)
            {
                var source = pixels.Slice(y * rowBytes, rowBytes);
                if (wide)
                    ToRgba16(source, rgba);
                else
                    ToRgba8(source, rgba);
                PngFilters.FilterBest(rgba, previous, bpp, filtered, scratch);
                zlib.Write(filtered);
                (rgba, previous) = (previous, rgba);
            }
        }

        using var output = new MemoryStream();
        output.Write(PngChunkReader.Signature);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, size.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..], size.Height);
        ihdr[8] = (byte)(wide ? 16 : 8);
        ihdr[9] = (byte)PngColorType.Rgba;
        WriteChunk(output, "IHDR"u8, ihdr);
        var data = compressed.GetBuffer().AsSpan(0, (int)compressed.Length);
        for (int offset = 0; offset < data.Length; offset += IdatChunkBytes)
            WriteChunk(output, "IDAT"u8, data.Slice(offset, Math.Min(IdatChunkBytes, data.Length - offset)));
        WriteChunk(output, "IEND"u8, []);
        return output.ToArray();
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        output.Write(word);
        byte[] typed = new byte[4 + data.Length];
        type.CopyTo(typed);
        data.CopyTo(typed.AsSpan(4));
        output.Write(typed);
        BinaryPrimitives.WriteUInt32BigEndian(word, Crc32.Compute(typed));
        output.Write(word);
    }

    private static void ToRgba8(ReadOnlySpan<byte> bgra, Span<byte> rgba)
    {
        for (int i = 0; i < bgra.Length; i += 4)
        {
            rgba[i] = bgra[i + 2];
            rgba[i + 1] = bgra[i + 1];
            rgba[i + 2] = bgra[i];
            rgba[i + 3] = bgra[i + 3];
        }
    }

    // Little-endian B, G, R, A in; big-endian R, G, B, A out.
    private static void ToRgba16(ReadOnlySpan<byte> bgra, Span<byte> rgba)
    {
        for (int i = 0; i < bgra.Length; i += 8)
        {
            rgba[i] = bgra[i + 5];
            rgba[i + 1] = bgra[i + 4];
            rgba[i + 2] = bgra[i + 3];
            rgba[i + 3] = bgra[i + 2];
            rgba[i + 4] = bgra[i + 1];
            rgba[i + 5] = bgra[i];
            rgba[i + 6] = bgra[i + 7];
            rgba[i + 7] = bgra[i + 6];
        }
    }
}
