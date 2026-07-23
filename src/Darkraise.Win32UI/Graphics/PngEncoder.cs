namespace Darkraise.Win32UI.Graphics;

using System;
using System.Buffers.Binary;
using System.IO;

/// <summary>
/// Minimal dependency-free PNG encoder (8-bit truecolor RGB, zlib stored/uncompressed blocks).
/// Lets controls export rasterized content (e.g. a <see cref="Controls.SignaturePad"/>) to PNG
/// without System.Drawing or WIC, so it stays NativeAOT-friendly.
/// </summary>
public static class PngEncoder
{
    /// <summary>Encode a row-major RGB pixel buffer (3 bytes per pixel: R, G, B) to PNG bytes.</summary>
    public static byte[] EncodeRgb(byte[] rgb, int width, int height) =>
        Encode(rgb, width, height, bytesPerPixel: 3, colorType: 2);

    /// <summary>
    /// Encode a row-major RGBA pixel buffer (4 bytes per pixel: R, G, B, A — STRAIGHT, non-premultiplied
    /// alpha, the PNG spec's own convention) to PNG bytes. <see cref="ImageSource"/> premultiplies on
    /// decode, so this is the encoder to hand-roll a real alpha-channel PNG (for tests or demos) rather
    /// than shipping an image asset.
    /// </summary>
    public static byte[] EncodeRgba(byte[] rgba, int width, int height) =>
        Encode(rgba, width, height, bytesPerPixel: 4, colorType: 6);

    private static byte[] Encode(byte[] pixels, int width, int height, int bytesPerPixel, byte colorType)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "Width and height must be positive.");

        // Validate sizes in 64-bit so a large width/height can't silently overflow int and bypass
        // these checks (the per-row +1 filter byte makes the raw buffer the largest allocation).
        long stride = (long)width * bytesPerPixel;
        long pixelBytes = stride * height;
        long rawLen = (long)height * (stride + 1);
        if (rawLen > 0x7FEFFFFF) // .NET max single-dimension array length
            throw new ArgumentOutOfRangeException(nameof(width), "Image is too large to encode.");
        if (pixels.Length < pixelBytes)
            throw new ArgumentException($"Pixel buffer too small: expected {pixelBytes}, got {pixels.Length}.", nameof(pixels));

        // Raw filtered scanlines: each row = filter byte (0 = none) + pixel bytes.
        int strideI = (int)stride;
        byte[] raw = new byte[(int)rawLen];
        int ri = 0;
        for (int y = 0; y < height; y++)
        {
            raw[ri++] = 0;
            Array.Copy(pixels, y * strideI, raw, ri, strideI);
            ri += strideI;
        }

        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]); // PNG signature

        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = colorType; // 2 = truecolor RGB, 6 = truecolor RGBA
        WriteChunk(ms, "IHDR", ihdr);

        // IDAT: zlib wrapper + stored (uncompressed) deflate blocks — no compression dependency.
        using var idat = new MemoryStream();
        idat.WriteByte(0x78); // CMF
        idat.WriteByte(0x01); // FLG
        int offset = 0;
        while (offset < raw.Length)
        {
            int len = Math.Min(65535, raw.Length - offset);
            bool last = offset + len >= raw.Length;
            idat.WriteByte((byte)(last ? 1 : 0)); // BFINAL, BTYPE=00 (stored)
            idat.WriteByte((byte)(len & 0xFF));
            idat.WriteByte((byte)((len >> 8) & 0xFF));
            int nlen = (~len) & 0xFFFF;
            idat.WriteByte((byte)(nlen & 0xFF));
            idat.WriteByte((byte)((nlen >> 8) & 0xFF));
            idat.Write(raw, offset, len);
            offset += len;
        }
        Span<byte> adler = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(adler, Adler32(raw));
        idat.Write(adler);
        WriteChunk(ms, "IDAT", idat.ToArray());

        WriteChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typeBytes, data));
        s.Write(crc);
    }

    private static uint Adler32(byte[] data)
    {
        const uint mod = 65521;
        uint a = 1,
            b = 0;
        foreach (byte d in data)
        {
            a = (a + d) % mod;
            b = (b + a) % mod;
        }
        return (b << 16) | a;
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Crc32(byte[] type, byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte b in type)
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (byte b in data)
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFF;
    }
}
