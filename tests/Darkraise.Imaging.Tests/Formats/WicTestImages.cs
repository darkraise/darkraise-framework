using System.IO.Compression;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Formats;

// Test-side image builders. Task 5's WicEncoder does not exist yet, so the round-trip fixtures are
// produced here from raw bytes: a minimal PNG writer (signature + IHDR + zlib IDAT + IEND with CRC32),
// a minimal BMP writer, and deterministic seeded pixel generators. WIC parses these as real images.
internal static class SyntheticImage
{
    // Opaque BGRA gradient: blue varies along x, green along y, red on the diagonal. Chosen so a
    // transposed or mirrored ingest changes the bytes rather than round-tripping unnoticed.
    public static byte[] Gradient(int width, int height)
    {
        var data = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int o = ((y * width) + x) * 4;
            data[o + 0] = (byte)(x * 255 / Math.Max(1, width - 1)); // B
            data[o + 1] = (byte)(y * 255 / Math.Max(1, height - 1)); // G
            data[o + 2] = (byte)((x + y) * 255 / Math.Max(1, width + height - 2)); // R
            data[o + 3] = 0xFF; // A opaque
        }
        return data;
    }

    // Deterministic BGRA8: each channel derived from (x, y, seed) so R and B differ (proves channel order).
    public static byte[] Bgra8(int width, int height, int seed)
    {
        var data = new byte[width * height * 4];
        int i = 0;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            data[i + 0] = (byte)((x * 7 + seed) & 0xFF); // B
            data[i + 1] = (byte)((y * 13 + seed) & 0xFF); // G
            data[i + 2] = (byte)((x * 3 + y * 5 + seed + 128) & 0xFF); // R (distinct from B)
            data[i + 3] = 0xFF; // A opaque
            i += 4;
        }
        return data;
    }

    // Deterministic BGRA16 (little-endian 16-bit per channel), R and B intentionally far apart.
    public static byte[] Bgra16(int width, int height, int seed)
    {
        var data = new byte[width * height * 8];
        int i = 0;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            ushort b = (ushort)((x * 257 + seed) & 0xFFFF);
            ushort g = (ushort)((y * 521 + seed) & 0xFFFF);
            ushort r = (ushort)((x * 131 + y * 977 + seed + 30000) & 0xFFFF);
            const ushort a = 0xFFFF;
            WriteU16Le(data, i + 0, b);
            WriteU16Le(data, i + 2, g);
            WriteU16Le(data, i + 4, r);
            WriteU16Le(data, i + 6, a);
            i += 8;
        }
        return data;
    }

    private static void WriteU16Le(byte[] d, int off, ushort v)
    {
        d[off] = (byte)(v & 0xFF);
        d[off + 1] = (byte)(v >> 8);
    }

    // Deterministic straight (non-premultiplied) BGRA8 with a varying alpha channel (0 at top-left, 255 at
    // bottom-right), so a decode that ignores alpha and one that honors it produce visibly different pixels.
    public static byte[] BgraWithAlpha(int width, int height)
    {
        var data = new byte[width * height * 4];
        int i = 0;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            data[i + 0] = (byte)((x * 7) & 0xFF); // B
            data[i + 1] = (byte)((y * 13) & 0xFF); // G
            data[i + 2] = (byte)((x * 3 + y * 5 + 128) & 0xFF); // R
            data[i + 3] = (byte)(((x + y) * 255) / Math.Max(1, width + height - 2)); // A: 0..255 ramp
            i += 4;
        }
        return data;
    }
}

internal static class PngBuilder
{
    private const int ColorTypeRgba = 6;

    // 8-bit RGBA PNG from BGRA8 pixels (channels swapped B<->R on encode so a WIC decode back to BGRA
    // round-trips the original bytes).
    public static byte[] FromBgra8(byte[] bgra, SizeI size)
    {
        int w = size.Width,
            h = size.Height;
        var raw = new byte[h * (1 + w * 4)]; // filter byte per scanline
        int src = 0,
            dst = 0;
        for (int y = 0; y < h; y++)
        {
            raw[dst++] = 0; // filter: none
            for (int x = 0; x < w; x++)
            {
                raw[dst + 0] = bgra[src + 2]; // R
                raw[dst + 1] = bgra[src + 1]; // G
                raw[dst + 2] = bgra[src + 0]; // B
                raw[dst + 3] = bgra[src + 3]; // A
                src += 4;
                dst += 4;
            }
        }
        return Assemble(w, h, bitDepth: 8, raw);
    }

    // 16-bit RGBA PNG from BGRA16 (LE) pixels; PNG samples are big-endian 16-bit with B<->R swapped.
    public static byte[] FromBgra16(byte[] bgra, SizeI size)
    {
        int w = size.Width,
            h = size.Height;
        var raw = new byte[h * (1 + w * 8)];
        int src = 0,
            dst = 0;
        for (int y = 0; y < h; y++)
        {
            raw[dst++] = 0;
            for (int x = 0; x < w; x++)
            {
                WriteU16Be(raw, dst + 0, ReadU16Le(bgra, src + 4)); // R
                WriteU16Be(raw, dst + 2, ReadU16Le(bgra, src + 2)); // G
                WriteU16Be(raw, dst + 4, ReadU16Le(bgra, src + 0)); // B
                WriteU16Be(raw, dst + 6, ReadU16Le(bgra, src + 6)); // A
                src += 8;
                dst += 8;
            }
        }
        return Assemble(w, h, bitDepth: 16, raw);
    }

    // The same 8-bit RGBA PNG, carrying an embedded ICC profile in an iCCP chunk.
    public static byte[] FromBgra8WithIcc(byte[] bgra, SizeI size, byte[] icc)
    {
        int w = size.Width,
            h = size.Height;
        var raw = new byte[h * (1 + w * 4)];
        int src = 0,
            dst = 0;
        for (int y = 0; y < h; y++)
        {
            raw[dst++] = 0;
            for (int x = 0; x < w; x++)
            {
                raw[dst + 0] = bgra[src + 2];
                raw[dst + 1] = bgra[src + 1];
                raw[dst + 2] = bgra[src + 0];
                raw[dst + 3] = bgra[src + 3];
                src += 4;
                dst += 4;
            }
        }
        return Assemble(w, h, bitDepth: 8, raw, icc);
    }

    // Declared IHDR dimensions that lie: header says w x h but the IDAT holds no matching pixels.
    public static byte[] WithDeclaredDims(int declaredW, int declaredH)
    {
        var raw = new byte[1 + 4]; // one bogus scanline; IHDR over-declares the real size
        return Assemble(declaredW, declaredH, bitDepth: 8, raw);
    }

    private static byte[] Assemble(int w, int h, int bitDepth, byte[] raw, byte[]? icc = null)
    {
        using var deflated = new MemoryStream();
        using (var z = new ZLibStream(deflated, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(raw, 0, raw.Length);
        return AssembleChunks(w, h, bitDepth, deflated.ToArray(), icc);
    }

    private static byte[] AssembleChunks(
        int w,
        int h,
        int bitDepth,
        byte[] idat,
        byte[]? icc = null
    )
    {
        using var body = new MemoryStream();
        body.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]); // PNG signature

        var ihdr = new byte[13];
        WriteU32Be(ihdr, 0, (uint)w);
        WriteU32Be(ihdr, 4, (uint)h);
        ihdr[8] = (byte)bitDepth;
        ihdr[9] = ColorTypeRgba;
        ihdr[10] = 0; // compression: deflate
        ihdr[11] = 0; // filter: adaptive
        ihdr[12] = 0; // interlace: none
        WriteChunk(body, "IHDR", ihdr);
        if (icc is not null)
        {
            WriteChunk(body, "iCCP", BuildICCP(icc));
        }
        WriteChunk(body, "IDAT", idat);
        WriteChunk(body, "IEND", []);
        return body.ToArray();
    }

    // iCCP: a Latin-1 profile name, a null terminator, compression method 0, then the zlib-compressed
    // profile. This is how a PNG carries an embedded ICC profile for WIC to surface.
    private static byte[] BuildICCP(byte[] profile)
    {
        using var chunk = new MemoryStream();
        foreach (char c in "embedded")
        {
            chunk.WriteByte((byte)c);
        }
        chunk.WriteByte(0); // name terminator
        chunk.WriteByte(0); // compression method: zlib
        using (var z = new ZLibStream(chunk, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(profile, 0, profile.Length);
        }
        return chunk.ToArray();
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        WriteU32Be(len, 0, (uint)data.Length);
        s.Write(len);
        var typeBytes = new byte[4];
        for (int i = 0; i < 4; i++)
            typeBytes[i] = (byte)type[i];
        s.Write(typeBytes);
        s.Write(data);
        uint crc = Crc32.Compute(typeBytes, data);
        Span<byte> crcBytes = stackalloc byte[4];
        WriteU32Be(crcBytes, 0, crc);
        s.Write(crcBytes);
    }

    private static void WriteU32Be(Span<byte> d, int off, uint v)
    {
        d[off + 0] = (byte)(v >> 24);
        d[off + 1] = (byte)(v >> 16);
        d[off + 2] = (byte)(v >> 8);
        d[off + 3] = (byte)v;
    }

    private static void WriteU16Be(byte[] d, int off, ushort v)
    {
        d[off + 0] = (byte)(v >> 8);
        d[off + 1] = (byte)(v & 0xFF);
    }

    private static ushort ReadU16Le(byte[] d, int off) => (ushort)(d[off] | (d[off + 1] << 8));
}

internal static class BmpBuilder
{
    // Top-down 32-bit BGRA BMP (negative height); pixel bytes are already BGRA so no swap on encode.
    public static byte[] FromBgra8(byte[] bgra, SizeI size)
    {
        int w = size.Width,
            h = size.Height;
        int pixelBytes = w * h * 4;
        int offBits = 14 + 40;
        var buf = new byte[offBits + pixelBytes];

        buf[0] = (byte)'B';
        buf[1] = (byte)'M';
        WriteU32Le(buf, 2, (uint)buf.Length);
        WriteU32Le(buf, 10, (uint)offBits);

        WriteU32Le(buf, 14, 40); // BITMAPINFOHEADER size
        WriteI32Le(buf, 18, w);
        WriteI32Le(buf, 22, -h); // negative => top-down
        WriteU16Le(buf, 26, 1); // planes
        WriteU16Le(buf, 28, 32); // bpp
        WriteU32Le(buf, 30, 0); // BI_RGB
        WriteU32Le(buf, 34, (uint)pixelBytes);

        Array.Copy(bgra, 0, buf, offBits, pixelBytes);
        return buf;
    }

    private static void WriteU32Le(byte[] d, int off, uint v)
    {
        d[off + 0] = (byte)v;
        d[off + 1] = (byte)(v >> 8);
        d[off + 2] = (byte)(v >> 16);
        d[off + 3] = (byte)(v >> 24);
    }

    private static void WriteI32Le(byte[] d, int off, int v) => WriteU32Le(d, off, (uint)v);

    private static void WriteU16Le(byte[] d, int off, ushort v)
    {
        d[off + 0] = (byte)v;
        d[off + 1] = (byte)(v >> 8);
    }
}

internal static class MalformedImages
{
    // Lying header: IHDR declares w x h (used with values over DocumentLimits) but carries no real pixels.
    public static byte[] PngWithDeclaredDims(int w, int h) => PngBuilder.WithDeclaredDims(w, h);

    // An unreadable stream: bytes matching no WIC container, so CreateDecoderFromStream fails and the
    // decode contract must surface a MalformedFileException (never a raw COMException). WIC's PNG decoder
    // is lenient with a merely corrupt/truncated IDAT (it returns degraded pixels), so an unrecognizable
    // stream is the deterministic corrupt-input case at the decode boundary.
    public static byte[] CorruptStream()
    {
        var bytes = new byte[256];
        Array.Fill(bytes, (byte)0x7A);
        return bytes;
    }
}

internal static class Crc32
{
    private static readonly uint[] Table = BuildTable();

    public static uint Compute(byte[] a, byte[] b)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte x in a)
            crc = (crc >> 8) ^ Table[(crc ^ x) & 0xFF];
        foreach (byte x in b)
            crc = (crc >> 8) ^ Table[(crc ^ x) & 0xFF];
        return crc ^ 0xFFFFFFFF;
    }

    private static uint[] BuildTable()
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
}
