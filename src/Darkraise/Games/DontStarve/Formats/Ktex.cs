namespace Darkraise.Games.DontStarve.Formats;

/// <summary>
/// A decoded Klei KTEX (.tex) texture: the largest mip level as straight RGBA8
/// (row-major, top-down).
/// </summary>
public sealed class KtexImage(int width, int height, byte[] rgba, KtexPixelFormat format)
{
    public int Width { get; } = width;
    public int Height { get; } = height;

    /// <summary>Straight (non-premultiplied) RGBA8, top-down, stride = Width*4.</summary>
    public byte[] Rgba { get; } = rgba;

    public KtexPixelFormat Format { get; } = format;
}

public enum KtexPixelFormat
{
    Dxt1 = 0,
    Dxt3 = 1,
    Dxt5 = 2,
    Rgba = 4,
    Rgb = 5,
    Unknown = 7,
}

/// <summary>
/// Reader for Klei's KTEX texture container (magic 'KTEX'). Parses the 32-bit
/// header bitfield + per-mip headers and decodes the largest mip. Supports
/// DXT1/DXT5 (the common character-mod formats) and raw RGBA. Pure BCL.
/// </summary>
public static class KtexDecoder
{
    private const uint Magic = 0x5845544B; // 'KTEX' little-endian

    public static bool TryDecode(ReadOnlySpan<byte> bytes, out KtexImage? image)
    {
        image = null;
        if (bytes.Length < 12)
            return false;
        uint magic = (uint)(bytes[0] | (bytes[1] << 8) | (bytes[2] << 16) | (bytes[3] << 24));
        if (magic != Magic)
            return false;

        uint header = (uint)(bytes[4] | (bytes[5] << 8) | (bytes[6] << 16) | (bytes[7] << 24));
        var format = (KtexPixelFormat)((header >> 4) & 0x1F);
        int numMips = (int)((header >> 13) & 0x1F);
        if (numMips <= 0 || numMips > 16)
            return false;

        // Mip headers: width u16, height u16, pitch u16, datasize u32 (10 bytes each).
        int hdr = 8;
        if (bytes.Length < hdr + numMips * 10)
            return false;

        int w0 = bytes[hdr] | (bytes[hdr + 1] << 8);
        int h0 = bytes[hdr + 2] | (bytes[hdr + 3] << 8);
        uint size0 = (uint)(bytes[hdr + 6] | (bytes[hdr + 7] << 8) | (bytes[hdr + 8] << 16) | (bytes[hdr + 9] << 24));
        if (w0 <= 0 || h0 <= 0 || w0 > 16384 || h0 > 16384)
            return false;

        int dataStart = hdr + numMips * 10;
        if (dataStart + size0 > (uint)bytes.Length)
            size0 = (uint)Math.Max(0, bytes.Length - dataStart);
        var mip0 = bytes.Slice(dataStart, (int)size0);

        byte[] rgba;
        switch (format)
        {
            case KtexPixelFormat.Dxt1:
                rgba = BlockCompression.DecodeBc1(mip0, w0, h0);
                break;
            case KtexPixelFormat.Dxt5:
                rgba = BlockCompression.DecodeBc3(mip0, w0, h0);
                break;
            case KtexPixelFormat.Rgba:
                rgba = DecodeRawRgba(mip0, w0, h0);
                break;
            default:
                return false;
        }

        // Klei stores texture rows bottom-to-top (OpenGL convention); flip to get
        // a conventional top-down image.
        FlipVertical(rgba, w0, h0);
        image = new KtexImage(w0, h0, rgba, format);
        return true;
    }

    private static byte[] DecodeRawRgba(ReadOnlySpan<byte> data, int width, int height)
    {
        // Klei raw textures are stored BGRA8888; convert to RGBA.
        var rgba = new byte[width * height * 4];
        int n = Math.Min(rgba.Length, data.Length);
        for (int i = 0; i + 3 < n; i += 4)
        {
            rgba[i] = data[i + 2];
            rgba[i + 1] = data[i + 1];
            rgba[i + 2] = data[i];
            rgba[i + 3] = data[i + 3];
        }
        return rgba;
    }

    private static void FlipVertical(byte[] rgba, int width, int height)
    {
        int stride = width * 4;
        var tmp = new byte[stride];
        for (int y = 0; y < height / 2; y++)
        {
            int top = y * stride;
            int bottom = (height - 1 - y) * stride;
            Array.Copy(rgba, top, tmp, 0, stride);
            Array.Copy(rgba, bottom, rgba, top, stride);
            Array.Copy(tmp, 0, rgba, bottom, stride);
        }
    }
}

/// <summary>
/// Writer for Klei KTEX textures: encodes straight RGBA8 (top-down) into a single-mip KTEX
/// as DXT1, DXT5 or raw RGBA. Reverses the decoder's vertical flip so a
/// decode→encode→decode round-trip preserves orientation. Pure BCL.
/// </summary>
public static class KtexEncoder
{
    private const uint Magic = 0x5845544B; // 'KTEX'

    /// <summary>The widest single-mip texture of this format whose row pitch fits the header's u16 field.</summary>
    public static int MaxWidth(KtexPixelFormat format) =>
        format switch
        {
            KtexPixelFormat.Dxt1 => 16384,
            KtexPixelFormat.Dxt5 => ushort.MaxValue / 16 * 4,
            KtexPixelFormat.Rgba => ushort.MaxValue / 4,
            _ => throw new NotSupportedException($"KtexEncoder writes Dxt1, Dxt5 or Rgba; got {format}."),
        };

    public static byte[] Encode(byte[] rgba, int width, int height, KtexPixelFormat format = KtexPixelFormat.Dxt5)
    {
        int maxWidth = MaxWidth(format);
        if (width <= 0 || width > maxWidth || height is <= 0 or > 16384)
            throw new ArgumentOutOfRangeException(
                nameof(width),
                $"A {format} KTEX must be 1-{maxWidth} px wide and 1-16384 px tall; got {width} x {height}."
            );

        // Klei stores rows bottom-up; the decoder flips on read, so flip on write.
        var flipped = FlipVertical(rgba, width, height);
        byte[] data = format switch
        {
            KtexPixelFormat.Dxt1 => BlockCompression.EncodeBc1(flipped, width, height),
            KtexPixelFormat.Rgba => RgbaToBgra(flipped),
            _ => BlockCompression.EncodeBc3(flipped, width, height),
        };

        uint header = 0;
        header |= ((uint)format & 0x1F) << 4; // pixel format
        header |= (1u & 0xF) << 9; // texture type = 1 (2D)
        header |= (1u & 0x1F) << 13; // mipmap count = 1
        header |= 0xFFFu << 20; // fill bits (Klei convention)

        ushort pitch = checked(
            (ushort)(format == KtexPixelFormat.Rgba ? width * 4 : (width + 3) / 4 * (format == KtexPixelFormat.Dxt1 ? 8 : 16))
        );

        using var ms = new MemoryStream();
        WriteU32(ms, Magic);
        WriteU32(ms, header);
        WriteU16(ms, (ushort)width);
        WriteU16(ms, (ushort)height);
        WriteU16(ms, pitch);
        WriteU32(ms, (uint)data.Length);
        ms.Write(data);
        return ms.ToArray();
    }

    private static byte[] FlipVertical(byte[] rgba, int width, int height)
    {
        int stride = width * 4;
        var outp = new byte[rgba.Length];
        for (int y = 0; y < height; y++)
            Array.Copy(rgba, y * stride, outp, (height - 1 - y) * stride, stride);
        return outp;
    }

    private static byte[] RgbaToBgra(byte[] rgba)
    {
        var bgra = new byte[rgba.Length];
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            bgra[i] = rgba[i + 2];
            bgra[i + 1] = rgba[i + 1];
            bgra[i + 2] = rgba[i];
            bgra[i + 3] = rgba[i + 3];
        }
        return bgra;
    }

    private static void WriteU16(Stream s, ushort v)
    {
        s.WriteByte((byte)(v & 0xFF));
        s.WriteByte((byte)(v >> 8));
    }

    private static void WriteU32(Stream s, uint v)
    {
        s.WriteByte((byte)(v & 0xFF));
        s.WriteByte((byte)((v >> 8) & 0xFF));
        s.WriteByte((byte)((v >> 16) & 0xFF));
        s.WriteByte((byte)((v >> 24) & 0xFF));
    }
}
