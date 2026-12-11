using Darkraise.Imaging.Codecs;

namespace Darkraise.Games.DontStarve.Formats;

/// <summary>
/// A decoded Klei KTEX (.tex) texture: the largest mip level as straight RGBA8
/// (row-major, top-down), after demultiplying the premultiplied colour the file stores.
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
/// DXT1/DXT3/DXT5 (the common character-mod formats) and raw RGBA. Pure BCL.
/// </summary>
public static class KtexDecoder
{
    private const uint Magic = 0x5845544B; // 'KTEX' little-endian

    /// <summary>
    /// Decodes the largest mip level under <see cref="DecodeLimits.Default"/>, as
    /// <see cref="TryDecode(ReadOnlySpan{byte}, out KtexImage, DecodeLimits, CancellationToken)"/> does.
    /// </summary>
    public static bool TryDecode(ReadOnlySpan<byte> bytes, out KtexImage? image) =>
        TryDecode(bytes, out image, DecodeLimits.Default, CancellationToken.None);

    /// <summary>
    /// Decodes the largest mip level to straight, top-down RGBA8. The level is checked before its pixel buffer is
    /// allocated, and a level holding at least half of the bytes it needs decodes the pixels its data covers and leaves
    /// the rest transparent.
    /// </summary>
    /// <param name="bytes">The whole file.</param>
    /// <param name="image">The decoded level, or null when the file is refused.</param>
    /// <param name="limits">
    /// The level is refused when it is wider than <see cref="DecodeLimits.MaxWidth"/>, taller than
    /// <see cref="DecodeLimits.MaxHeight"/> or has more pixels than <see cref="DecodeLimits.MaxPixels"/>. A level wider
    /// or taller than 16384 px is refused whatever the limits allow.
    /// </param>
    /// <param name="cancellationToken">Checked before anything is allocated, then once per row while decoding.</param>
    /// <returns>
    /// False when the file is not a KTEX, its pixel format does not decode, its largest level is over a limit or the
    /// 16384 px ceiling, or that level holds fewer than half of the bytes it needs.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="limits"/> is null.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static bool TryDecode(
        ReadOnlySpan<byte> bytes,
        out KtexImage? image,
        DecodeLimits limits,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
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

        int pitch0 = bytes[hdr + 4] | (bytes[hdr + 5] << 8);
        if (KtexPixels.Admit(format, w0, h0, pitch0, mip0.Length, limits) != KtexAdmission.Admitted)
            return false;
        byte[] rgba = KtexPixels.DecodeStored(format, mip0, w0, h0, pitch0, cancellationToken)!;
        // Klei stores rows bottom-to-top (OpenGL convention); flip to a conventional top-down image.
        KtexPixels.FlipInPlace(rgba, w0, h0, cancellationToken);
        KtexPixels.Demultiply(rgba, cancellationToken);
        image = new KtexImage(w0, h0, rgba, format);
        return true;
    }
}

/// <summary>
/// Writer for Klei KTEX textures: encodes straight RGBA8 (top-down) into a KTEX, one mip level
/// or a halving chain, as DXT1, DXT3, DXT5 or raw RGBA. Reverses the decoder's vertical flip so a
/// decode→encode→decode round-trip preserves orientation. Pure BCL.
/// </summary>
public static class KtexEncoder
{
    /// <summary>The widest single-mip texture of this format whose row pitch fits the header's u16 field.</summary>
    public static int MaxWidth(KtexPixelFormat format) =>
        format switch
        {
            KtexPixelFormat.Dxt1 => 16384,
            KtexPixelFormat.Dxt3 or KtexPixelFormat.Dxt5 => ushort.MaxValue / 16 * 4,
            KtexPixelFormat.Rgba => ushort.MaxValue / 4,
            _ => throw new NotSupportedException($"KtexEncoder writes Dxt1, Dxt3, Dxt5 or Rgba; got {format}."),
        };

    /// <param name="rgba">The source pixels, four bytes per pixel.</param>
    /// <param name="width">The width of the full-size image in pixels.</param>
    /// <param name="height">The height of the full-size image in pixels.</param>
    /// <param name="format">The pixel format to write.</param>
    /// <param name="mipCount">How many levels to write, the full-size image first and each next one half the size of
    /// the last; capped where a level would reach one pixel in both directions. The smaller levels are built from
    /// <paramref name="rgba"/>, so a texture opened with a chain can be saved with one.</param>
    public static byte[] Encode(
        byte[] rgba,
        int width,
        int height,
        KtexPixelFormat format = KtexPixelFormat.Dxt5,
        int mipCount = 1
    )
    {
        int maxWidth = MaxWidth(format);
        if (width <= 0 || width > maxWidth || height is <= 0 or > 16384)
            throw new ArgumentOutOfRangeException(
                nameof(width),
                $"A {format} KTEX must be 1-{maxWidth} px wide and 1-16384 px tall; got {width} x {height}."
            );

        // The header's mip count field holds 5 bits.
        int count = Math.Clamp(Math.Min(mipCount, FullChain(width, height)), 1, 31);
        var levels = new List<KtexLevel>(count);
        byte[] level = rgba;
        int w = width,
            h = height;
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
                (level, w, h) = Halve(level, w, h);
            byte[] premultiplied = (byte[])level.Clone();
            KtexPixels.Premultiply(premultiplied);
            levels.Add(new KtexLevel(w, h, premultiplied));
        }
        // MaxWidth above admits only Dxt1, Dxt3, Dxt5 and Rgba.
        return KtexFile.FromLevels(format, levels).ToBytes();
    }

    private static int FullChain(int width, int height)
    {
        int levels = 1;
        while (width > 1 || height > 1)
        {
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
            levels++;
        }
        return levels;
    }

    // A 2x2 box filter on straight alpha. Colour is weighted by alpha, so the invisible colour of a transparent pixel
    // does not bleed into its visible neighbours as a dark fringe.
    private static (byte[] Rgba, int Width, int Height) Halve(byte[] rgba, int width, int height)
    {
        int w = Math.Max(1, width / 2),
            h = Math.Max(1, height / 2);
        var outp = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                long r = 0,
                    g = 0,
                    b = 0,
                    a = 0,
                    plainR = 0,
                    plainG = 0,
                    plainB = 0;
                int count = 0;
                for (int dy = 0; dy < 2; dy++)
                {
                    int sy = Math.Min(height - 1, y * 2 + dy);
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int sx = Math.Min(width - 1, x * 2 + dx);
                        int i = (sy * width + sx) * 4;
                        int alpha = rgba[i + 3];
                        r += rgba[i] * alpha;
                        g += rgba[i + 1] * alpha;
                        b += rgba[i + 2] * alpha;
                        a += alpha;
                        plainR += rgba[i];
                        plainG += rgba[i + 1];
                        plainB += rgba[i + 2];
                        count++;
                    }
                }
                int o = (y * w + x) * 4;
                if (a > 0)
                {
                    outp[o] = (byte)((r + a / 2) / a);
                    outp[o + 1] = (byte)((g + a / 2) / a);
                    outp[o + 2] = (byte)((b + a / 2) / a);
                }
                else
                {
                    outp[o] = (byte)((plainR + count / 2) / count);
                    outp[o + 1] = (byte)((plainG + count / 2) / count);
                    outp[o + 2] = (byte)((plainB + count / 2) / count);
                }
                outp[o + 3] = (byte)((a + count / 2) / count);
            }
        }
        return (outp, w, h);
    }
}
