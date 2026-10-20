namespace Darkraise.Samples;

using System.Buffers.Binary;
using System.IO.Compression;

/// <summary>
/// The PNG writer of the capture harnesses, linked into the Win32UI Demo and the Win32UI Showcase: truecolor RGB from
/// a window's BGRA capture. Hand-rolled so a NativeAOT sample needs no imaging library.
/// </summary>
internal static class CapturePng
{
    /// <summary>
    /// A PNG of <paramref name="bgra"/>, <paramref name="width"/> x <paramref name="height"/> pixels at a stride of
    /// width * 4; alpha is dropped.
    /// </summary>
    internal static byte[] Encode(byte[] bgra, int width, int height)
    {
        // Build raw filtered scanlines: each row = filter byte (0) + RGB triples.
        int stride = width * 3;
        byte[] raw = new byte[height * (stride + 1)];
        int ri = 0;
        for (int y = 0; y < height; y++)
        {
            raw[ri++] = 0; // filter: none
            int rowStart = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                int p = rowStart + x * 4;
                raw[ri++] = bgra[p + 2]; // R
                raw[ri++] = bgra[p + 1]; // G
                raw[ri++] = bgra[p + 0]; // B
            }
        }

        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        // IHDR
        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // colour type: truecolor
        ihdr[10] = 0; // compression
        ihdr[11] = 0; // filter
        ihdr[12] = 0; // interlace
        WriteChunk(ms, "IHDR", ihdr);

        // Deflated, not stored: a stored 1800 x 1300 capture is about 7 MB, which an image viewer may reduce to a
        // palette, so a smooth gradient reads as banding that is not in the pixels.
        using var idat = new MemoryStream();
        using (var zlib = new ZLibStream(idat, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(raw);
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
        uint crc = Crc32(typeBytes, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        s.Write(crcBytes);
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
