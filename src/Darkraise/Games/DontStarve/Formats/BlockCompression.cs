namespace Darkraise.Games.DontStarve.Formats;

/// <summary>
/// Decoders for S3TC / BCn block-compressed texture data (DXT1/BC1, DXT3/BC2 and DXT5/BC3),
/// used by Klei KTEX textures and DDS files. Pure BCL, no external dependencies.
/// Output is straight (non-premultiplied) RGBA8, row-major, top-down.
/// </summary>
public static class BlockCompression
{
    /// <summary>Decode DXT1 (BC1) data into RGBA8. <paramref name="data"/> holds 8-byte blocks.</summary>
    public static byte[] DecodeBc1(ReadOnlySpan<byte> data, int width, int height) =>
        DecodeBc1(data, width, height, CancellationToken.None);

    internal static byte[] DecodeBc1(ReadOnlySpan<byte> data, int width, int height, CancellationToken cancellationToken)
    {
        var rgba = new byte[width * height * 4];
        int blocksX = (width + 3) / 4;
        int blocksY = (height + 3) / 4;
        int offset = 0;
        Span<byte> colors = stackalloc byte[16]; // 4 colors × RGBA

        for (int by = 0; by < blocksY; by++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int bx = 0; bx < blocksX; bx++)
            {
                if (offset + 8 > data.Length)
                    return rgba;
                DecodeColorBlock(data.Slice(offset, 8), colors, out uint indices, allowAlpha: true);
                offset += 8;
                WriteBlock(rgba, width, height, bx, by, colors, indices, alpha: null);
            }
        }
        return rgba;
    }

    /// <summary>Decode DXT5 (BC3) data into RGBA8. <paramref name="data"/> holds 16-byte blocks.</summary>
    public static byte[] DecodeBc3(ReadOnlySpan<byte> data, int width, int height) =>
        DecodeBc3(data, width, height, CancellationToken.None);

    internal static byte[] DecodeBc3(ReadOnlySpan<byte> data, int width, int height, CancellationToken cancellationToken)
    {
        var rgba = new byte[width * height * 4];
        int blocksX = (width + 3) / 4;
        int blocksY = (height + 3) / 4;
        int offset = 0;
        Span<byte> colors = stackalloc byte[16];
        Span<byte> alpha = stackalloc byte[16];

        for (int by = 0; by < blocksY; by++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int bx = 0; bx < blocksX; bx++)
            {
                if (offset + 16 > data.Length)
                    return rgba;
                DecodeAlphaBlock(data.Slice(offset, 8), alpha);
                DecodeColorBlock(data.Slice(offset + 8, 8), colors, out uint indices, allowAlpha: false);
                offset += 16;
                WriteBlock(rgba, width, height, bx, by, colors, indices, alpha);
            }
        }
        return rgba;
    }

    /// <summary>Decode DXT3 (BC2) data into RGBA8. <paramref name="data"/> holds 16-byte blocks.</summary>
    internal static byte[] DecodeBc2(
        ReadOnlySpan<byte> data,
        int width,
        int height,
        CancellationToken cancellationToken = default
    )
    {
        var rgba = new byte[width * height * 4];
        int blocksX = (width + 3) / 4;
        int blocksY = (height + 3) / 4;
        int offset = 0;
        Span<byte> colors = stackalloc byte[16];
        Span<byte> alpha = stackalloc byte[16];

        for (int by = 0; by < blocksY; by++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int bx = 0; bx < blocksX; bx++)
            {
                if (offset + 16 > data.Length)
                    return rgba;
                DecodeExplicitAlpha(data.Slice(offset, 8), alpha);
                DecodeColorBlock(data.Slice(offset + 8, 8), colors, out uint indices, allowAlpha: false);
                offset += 16;
                WriteBlock(rgba, width, height, bx, by, colors, indices, alpha);
            }
        }
        return rgba;
    }

    /// <summary>Decodes one 8-byte DXT1 block into 16 RGBA pixels, row-major, as <see cref="DecodeBc1(ReadOnlySpan{byte}, int, int)"/> would.</summary>
    internal static void DecodeBc1Block(ReadOnlySpan<byte> src8, Span<byte> rgba64)
    {
        Span<byte> colors = stackalloc byte[16];
        DecodeColorBlock(src8, colors, out uint indices, allowAlpha: true);
        WriteBlock(rgba64, colors, indices, alpha: null);
    }

    /// <summary>Decodes one 16-byte DXT5 block into 16 RGBA pixels, row-major, as <see cref="DecodeBc3(ReadOnlySpan{byte}, int, int)"/> would.</summary>
    internal static void DecodeBc3Block(ReadOnlySpan<byte> src16, Span<byte> rgba64)
    {
        Span<byte> colors = stackalloc byte[16];
        Span<byte> alpha = stackalloc byte[16];
        DecodeAlphaBlock(src16[..8], alpha);
        DecodeColorBlock(src16.Slice(8, 8), colors, out uint indices, allowAlpha: false);
        WriteBlock(rgba64, colors, indices, alpha);
    }

    /// <summary>Decodes one 16-byte DXT3 block into 16 RGBA pixels, row-major, as <see cref="DecodeBc2"/> would.</summary>
    internal static void DecodeBc2Block(ReadOnlySpan<byte> src16, Span<byte> rgba64)
    {
        Span<byte> colors = stackalloc byte[16];
        Span<byte> alpha = stackalloc byte[16];
        DecodeExplicitAlpha(src16[..8], alpha);
        DecodeColorBlock(src16.Slice(8, 8), colors, out uint indices, allowAlpha: false);
        WriteBlock(rgba64, colors, indices, alpha);
    }

    private static void DecodeExplicitAlpha(ReadOnlySpan<byte> block, Span<byte> alpha)
    {
        for (int pixel = 0; pixel < 16; pixel++)
            alpha[pixel] = (byte)(((block[pixel >> 1] >> ((pixel & 1) * 4)) & 0xF) * 17);
    }

    private static void WriteBlock(Span<byte> rgba64, ReadOnlySpan<byte> colors, uint indices, ReadOnlySpan<byte> alpha)
    {
        for (int pixel = 0; pixel < 16; pixel++)
        {
            int ci = (int)((indices >> (2 * pixel)) & 0x3) * 4;
            int dst = pixel * 4;
            rgba64[dst] = colors[ci];
            rgba64[dst + 1] = colors[ci + 1];
            rgba64[dst + 2] = colors[ci + 2];
            rgba64[dst + 3] = alpha.IsEmpty ? colors[ci + 3] : alpha[pixel];
        }
    }

    private static void DecodeColorBlock(ReadOnlySpan<byte> block, Span<byte> colors, out uint indices, bool allowAlpha)
    {
        ushort c0 = (ushort)(block[0] | (block[1] << 8));
        ushort c1 = (ushort)(block[2] | (block[3] << 8));
        indices = (uint)(block[4] | (block[5] << 8) | (block[6] << 16) | (block[7] << 24));

        Rgb565(c0, out byte r0, out byte g0, out byte b0);
        Rgb565(c1, out byte r1, out byte g1, out byte b1);

        colors[0] = r0;
        colors[1] = g0;
        colors[2] = b0;
        colors[3] = 255;
        colors[4] = r1;
        colors[5] = g1;
        colors[6] = b1;
        colors[7] = 255;

        if (c0 > c1 || !allowAlpha)
        {
            colors[8] = (byte)((2 * r0 + r1) / 3);
            colors[9] = (byte)((2 * g0 + g1) / 3);
            colors[10] = (byte)((2 * b0 + b1) / 3);
            colors[11] = 255;
            colors[12] = (byte)((r0 + 2 * r1) / 3);
            colors[13] = (byte)((g0 + 2 * g1) / 3);
            colors[14] = (byte)((b0 + 2 * b1) / 3);
            colors[15] = 255;
        }
        else
        {
            colors[8] = (byte)((r0 + r1) / 2);
            colors[9] = (byte)((g0 + g1) / 2);
            colors[10] = (byte)((b0 + b1) / 2);
            colors[11] = 255;
            colors[12] = 0;
            colors[13] = 0;
            colors[14] = 0;
            colors[15] = 0; // transparent
        }
    }

    private static void DecodeAlphaBlock(ReadOnlySpan<byte> block, Span<byte> alpha)
    {
        Span<byte> a = stackalloc byte[8];
        a[0] = block[0];
        a[1] = block[1];
        if (a[0] > a[1])
        {
            for (int i = 1; i <= 6; i++)
                a[i + 1] = (byte)(((7 - i) * a[0] + i * a[1]) / 7);
        }
        else
        {
            for (int i = 1; i <= 4; i++)
                a[i + 1] = (byte)(((5 - i) * a[0] + i * a[1]) / 5);
            a[6] = 0;
            a[7] = 255;
        }

        ulong bits = 0;
        for (int i = 0; i < 6; i++)
            bits |= (ulong)block[2 + i] << (8 * i);

        for (int i = 0; i < 16; i++)
        {
            int code = (int)((bits >> (3 * i)) & 0x7);
            alpha[i] = a[code];
        }
    }

    private static void WriteBlock(
        byte[] rgba,
        int width,
        int height,
        int bx,
        int by,
        ReadOnlySpan<byte> colors,
        uint indices,
        ReadOnlySpan<byte> alpha
    )
    {
        for (int py = 0; py < 4; py++)
        {
            int y = by * 4 + py;
            if (y >= height)
                break;
            for (int px = 0; px < 4; px++)
            {
                int x = bx * 4 + px;
                if (x >= width)
                    continue;
                int pixel = py * 4 + px;
                int ci = (int)((indices >> (2 * pixel)) & 0x3) * 4;
                int dst = (y * width + x) * 4;
                rgba[dst] = colors[ci];
                rgba[dst + 1] = colors[ci + 1];
                rgba[dst + 2] = colors[ci + 2];
                rgba[dst + 3] = alpha.IsEmpty ? colors[ci + 3] : alpha[pixel];
            }
        }
    }

    private static void Rgb565(ushort c, out byte r, out byte g, out byte b)
    {
        int r5 = (c >> 11) & 0x1F;
        int g6 = (c >> 5) & 0x3F;
        int b5 = c & 0x1F;
        r = (byte)((r5 << 3) | (r5 >> 2));
        g = (byte)((g6 << 2) | (g6 >> 4));
        b = (byte)((b5 << 3) | (b5 >> 2));
    }

    // ── Encoders (RGBA8 → compressed blocks) ─────────────────────────────────
    // Bounding-box endpoint selection: simple, fast, decent quality (lossy).

    /// <summary>Encode RGBA8 to DXT1 (BC1) 8-byte blocks (opaque; alpha ignored).</summary>
    public static byte[] EncodeBc1(byte[] rgba, int width, int height)
    {
        int bw = (width + 3) / 4,
            bh = (height + 3) / 4;
        var outp = new byte[bw * bh * 8];
        // Each block row reads the source and writes only its own blocks, so rows encode in parallel to the serial bytes.
        ForRows(
            bh,
            bw,
            gy =>
            {
                for (int gx = 0; gx < bw; gx++)
                    EncodeBc1Block(rgba, width, height, gx, gy, outp.AsSpan((gy * bw + gx) * 8, 8));
            }
        );
        return outp;
    }

    private static void ForRows(int rows, int blocksPerRow, Action<int> row)
    {
        if ((long)rows * blocksPerRow >= 4096)
            Parallel.For(0, rows, row);
        else
            for (int r = 0; r < rows; r++)
                row(r);
    }

    /// <summary>Encode RGBA8 to DXT5 (BC3) 16-byte blocks (alpha + color).</summary>
    public static byte[] EncodeBc3(byte[] rgba, int width, int height)
    {
        int bw = (width + 3) / 4,
            bh = (height + 3) / 4;
        var outp = new byte[bw * bh * 16];
        ForRows(
            bh,
            bw,
            gy =>
            {
                for (int gx = 0; gx < bw; gx++)
                    EncodeBc3Block(rgba, width, height, gx, gy, outp.AsSpan((gy * bw + gx) * 16, 16));
            }
        );
        return outp;
    }

    /// <summary>Encode RGBA8 to DXT3 (BC2) 16-byte blocks (four-bit alpha + color).</summary>
    internal static byte[] EncodeBc2(byte[] rgba, int width, int height)
    {
        int bw = (width + 3) / 4,
            bh = (height + 3) / 4;
        var outp = new byte[bw * bh * 16];
        ForRows(
            bh,
            bw,
            gy =>
            {
                for (int gx = 0; gx < bw; gx++)
                    EncodeBc2Block(rgba, width, height, gx, gy, outp.AsSpan((gy * bw + gx) * 16, 16));
            }
        );
        return outp;
    }

    internal static void EncodeBc1Block(byte[] rgba, int width, int height, int gx, int gy, Span<byte> dst8)
    {
        Span<byte> block = stackalloc byte[16 * 4];
        GatherBlock(rgba, width, height, gx, gy, block);
        EncodeColorBlock(block, dst8);
    }

    internal static void EncodeBc3Block(byte[] rgba, int width, int height, int gx, int gy, Span<byte> dst16)
    {
        Span<byte> block = stackalloc byte[16 * 4];
        GatherBlock(rgba, width, height, gx, gy, block);
        EncodeAlphaBlock(block, dst16[..8]);
        EncodeColorBlock(block, dst16.Slice(8, 8));
    }

    internal static void EncodeBc2Block(byte[] rgba, int width, int height, int gx, int gy, Span<byte> dst16)
    {
        Span<byte> block = stackalloc byte[16 * 4];
        GatherBlock(rgba, width, height, gx, gy, block);
        EncodeBc2Block(block, dst16);
    }

    /// <summary>Encodes 16 RGBA pixels, row-major, into one DXT1 block, as <see cref="EncodeBc1Block(byte[], int, int, int, int, Span{byte})"/> would.</summary>
    internal static void EncodeBc1Block(ReadOnlySpan<byte> block64, Span<byte> dst8) => EncodeColorBlock(block64, dst8);

    /// <summary>Encodes 16 RGBA pixels, row-major, into one DXT5 block, as <see cref="EncodeBc3Block(byte[], int, int, int, int, Span{byte})"/> would.</summary>
    internal static void EncodeBc3Block(ReadOnlySpan<byte> block64, Span<byte> dst16)
    {
        EncodeAlphaBlock(block64, dst16[..8]);
        EncodeColorBlock(block64, dst16.Slice(8, 8));
    }

    /// <summary>Encodes 16 RGBA pixels, row-major, into one DXT3 block, as <see cref="EncodeBc2Block(byte[], int, int, int, int, Span{byte})"/> would.</summary>
    internal static void EncodeBc2Block(ReadOnlySpan<byte> block64, Span<byte> dst16)
    {
        for (int j = 0; j < 8; j++)
            dst16[j] = (byte)(AlphaNibble(block64[j * 8 + 3]) | (AlphaNibble(block64[j * 8 + 7]) << 4));
        EncodeColorBlock(block64, dst16.Slice(8, 8));
    }

    private static int AlphaNibble(byte alpha) => (alpha * 15 + 127) / 255;

    private static void GatherBlock(byte[] rgba, int width, int height, int gx, int gy, Span<byte> block)
    {
        for (int py = 0; py < 4; py++)
        for (int px = 0; px < 4; px++)
        {
            int x = Math.Min(gx * 4 + px, width - 1);
            int y = Math.Min(gy * 4 + py, height - 1);
            int s = (y * width + x) * 4;
            int d = (py * 4 + px) * 4;
            block[d] = rgba[s];
            block[d + 1] = rgba[s + 1];
            block[d + 2] = rgba[s + 2];
            block[d + 3] = rgba[s + 3];
        }
    }

    private static void EncodeColorBlock(ReadOnlySpan<byte> block, Span<byte> dst)
    {
        int minR = 255,
            minG = 255,
            minB = 255,
            maxR = 0,
            maxG = 0,
            maxB = 0;
        for (int i = 0; i < 16; i++)
        {
            int p = i * 4,
                r = block[p],
                g = block[p + 1],
                b = block[p + 2];
            if (r < minR)
                minR = r;
            if (g < minG)
                minG = g;
            if (b < minB)
                minB = b;
            if (r > maxR)
                maxR = r;
            if (g > maxG)
                maxG = g;
            if (b > maxB)
                maxB = b;
        }

        ushort c0 = To565(maxR, maxG, maxB);
        ushort c1 = To565(minR, minG, minB);
        if (c0 < c1)
            (c0, c1) = (c1, c0); // 4-color mode requires c0 > c1

        From565(c0, out int r0, out int g0, out int b0);
        From565(c1, out int r1, out int g1, out int b1);
        Span<int> pr = [r0, r1, (2 * r0 + r1) / 3, (r0 + 2 * r1) / 3];
        Span<int> pg = [g0, g1, (2 * g0 + g1) / 3, (g0 + 2 * g1) / 3];
        Span<int> pb = [b0, b1, (2 * b0 + b1) / 3, (b0 + 2 * b1) / 3];

        uint indices = 0;
        for (int i = 0; i < 16; i++)
        {
            int p = i * 4,
                r = block[p],
                g = block[p + 1],
                b = block[p + 2];
            int best = 0,
                bestD = int.MaxValue;
            for (int k = 0; k < 4; k++)
            {
                int dr = r - pr[k],
                    dg = g - pg[k],
                    db = b - pb[k];
                int d = dr * dr + dg * dg + db * db;
                if (d < bestD)
                {
                    bestD = d;
                    best = k;
                }
            }
            indices |= (uint)best << (2 * i);
        }

        dst[0] = (byte)(c0 & 0xFF);
        dst[1] = (byte)(c0 >> 8);
        dst[2] = (byte)(c1 & 0xFF);
        dst[3] = (byte)(c1 >> 8);
        dst[4] = (byte)(indices & 0xFF);
        dst[5] = (byte)((indices >> 8) & 0xFF);
        dst[6] = (byte)((indices >> 16) & 0xFF);
        dst[7] = (byte)((indices >> 24) & 0xFF);
    }

    private static void EncodeAlphaBlock(ReadOnlySpan<byte> block, Span<byte> dst)
    {
        int a0 = 0,
            a1 = 255;
        for (int i = 0; i < 16; i++)
        {
            int a = block[i * 4 + 3];
            if (a > a0)
                a0 = a;
            if (a < a1)
                a1 = a;
        }

        dst[0] = (byte)a0;
        dst[1] = (byte)a1;
        if (a0 == a1)
        {
            for (int i = 2; i < 8; i++)
                dst[i] = 0; // all indices 0 → a0
            return;
        }

        // 8-alpha interpolation (a0 > a1 mode), matching the decoder.
        Span<int> pal =
        [
            a0,
            a1,
            ((6 * a0 + a1) / 7),
            ((5 * a0 + 2 * a1) / 7),
            ((4 * a0 + 3 * a1) / 7),
            ((3 * a0 + 4 * a1) / 7),
            ((2 * a0 + 5 * a1) / 7),
            ((a0 + 6 * a1) / 7),
        ];

        ulong bits = 0;
        for (int i = 0; i < 16; i++)
        {
            int a = block[i * 4 + 3];
            int best = 0,
                bestD = int.MaxValue;
            for (int k = 0; k < 8; k++)
            {
                int d = Math.Abs(a - pal[k]);
                if (d < bestD)
                {
                    bestD = d;
                    best = k;
                }
            }
            bits |= (ulong)best << (3 * i);
        }
        for (int i = 0; i < 6; i++)
            dst[2 + i] = (byte)((bits >> (8 * i)) & 0xFF);
    }

    private static ushort To565(int r, int g, int b) => (ushort)(((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3));

    private static void From565(ushort c, out int r, out int g, out int b)
    {
        int r5 = (c >> 11) & 0x1F,
            g6 = (c >> 5) & 0x3F,
            b5 = c & 0x1F;
        r = (r5 << 3) | (r5 >> 2);
        g = (g6 << 2) | (g6 >> 4);
        b = (b5 << 3) | (b5 >> 2);
    }
}
