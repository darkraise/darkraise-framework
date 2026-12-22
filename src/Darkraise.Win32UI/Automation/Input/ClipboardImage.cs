using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Win32UI.Automation.Input;

/// <summary>The two forms an image takes on the clipboard, built from premultiplied BGRA8 rows, top-down, unpadded.</summary>
internal static class ClipboardImage
{
    private const int V5HeaderSize = 124;
    private const uint BiBitfields = 3;
    private const uint LcsSrgb = 0x73524742;

    /// <summary>
    /// A <c>BITMAPV5HEADER</c> and bottom-up 32-bit pixels with straight alpha: what <c>CF_DIBV5</c> holds, and what
    /// Windows makes <c>CF_DIB</c> and <c>CF_BITMAP</c> from for programs that ask for those.
    /// </summary>
    public static byte[] DibV5(ReadOnlySpan<byte> bgraPremultiplied, int width, int height)
    {
        Check(bgraPremultiplied, width, height);
        int rowBytes = width * 4;
        var dib = new byte[V5HeaderSize + (rowBytes * height)];
        Span<byte> header = dib.AsSpan(0, V5HeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(header, V5HeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], width);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], height);
        BinaryPrimitives.WriteUInt16LittleEndian(header[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header[14..], 32);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], BiBitfields);
        BinaryPrimitives.WriteUInt32LittleEndian(header[20..], (uint)(rowBytes * height));
        BinaryPrimitives.WriteUInt32LittleEndian(header[40..], 0x00FF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(header[44..], 0x0000FF00);
        BinaryPrimitives.WriteUInt32LittleEndian(header[48..], 0x000000FF);
        BinaryPrimitives.WriteUInt32LittleEndian(header[52..], 0xFF000000);
        BinaryPrimitives.WriteUInt32LittleEndian(header[56..], LcsSrgb);

        for (int y = 0; y < height; y++)
        {
            Span<byte> row = dib.AsSpan(V5HeaderSize + ((height - 1 - y) * rowBytes), rowBytes);
            bgraPremultiplied.Slice(y * rowBytes, rowBytes).CopyTo(row);
            Unpremultiply(row);
        }

        return dib;
    }

    /// <summary>A PNG file of the image with straight alpha: what programs that keep transparency read.</summary>
    public static byte[] Png(ReadOnlySpan<byte> bgraPremultiplied, int width, int height)
    {
        Check(bgraPremultiplied, width, height);
        int rowBytes = width * 4;
        using var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y)[..rowBytes];
            bgraPremultiplied.Slice(y * rowBytes, rowBytes).CopyTo(row);
            for (int x = 0; x < rowBytes; x += 4)
                (row[x], row[x + 2]) = (row[x + 2], row[x]);
            Unpremultiply(row);
        }

        using var stream = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(buffer)], stream, new EncoderOptions());
        return stream.ToArray();
    }

    private static void Check(ReadOnlySpan<byte> pixels, int width, int height)
    {
        if (width < 1 || height < 1 || (long)width * height * 4 != pixels.Length)
            throw new ArgumentException($"{pixels.Length} bytes are not a {width}x{height} BGRA8 image.", nameof(pixels));
    }

    // The colour channels are the three bytes before alpha, in either order.
    private static void Unpremultiply(Span<byte> row)
    {
        for (int x = 0; x < row.Length; x += 4)
        {
            int alpha = row[x + 3];
            if (alpha is 0 or 255)
                continue;

            for (int c = 0; c < 3; c++)
                row[x + c] = (byte)Math.Min(255, ((row[x + c] * 255) + (alpha / 2)) / alpha);
        }
    }
}
