namespace Darkraise.Games.DontStarve.Formats;

/// <summary>
/// Saves an edited level 0 into an existing KTEX, re-encoding only the blocks whose pixels changed (found by comparing
/// with the stored pixels, so no caller-supplied rectangle can be forgotten) and, per lower mip level, only the blocks
/// whose level-0 footprint holds a changed block. Every other block keeps its stored bytes.
/// </summary>
public static class KtexBlockPatch
{
    public static KtexFile Apply(KtexFile original, byte[] newLevel0)
    {
        var format = original.Format;
        var m0 = original.Mips[0];
        int w = m0.Width,
            h = m0.Height;
        if (newLevel0.Length != w * h * 4)
            throw new ArgumentException($"Level 0 is {w} x {h}; got {newLevel0.Length} bytes.", nameof(newLevel0));
        int bs = format switch
        {
            KtexPixelFormat.Dxt1 or KtexPixelFormat.Dxt5 => 4,
            KtexPixelFormat.Rgba or KtexPixelFormat.Rgb => 1,
            _ => throw new NotSupportedException($"KTEX pixel format {format} cannot be patched."),
        };

        // Block rows are anchored at the stored (bottom-up) first row, so compare in stored orientation.
        byte[] newStored = KtexPixels.Flip(newLevel0, w, h);
        byte[] oldStored = KtexPixels.DecodeStored(format, m0.Data, w, h, m0.Pitch)!;
        int bx0 = (w + bs - 1) / bs,
            by0 = (h + bs - 1) / bs;
        var changed = new bool[bx0 * by0];
        for (int i = 0; i < w * h; i++)
            if (!newStored.AsSpan(i * 4, 4).SequenceEqual(oldStored.AsSpan(i * 4, 4)))
                changed[(i / w) / bs * bx0 + (i % w) / bs] = true;

        var result = new KtexFile { Header = original.Header };
        result.Mips.Add(
            new KtexMip(w, h, m0.Pitch, PatchLevel(format, m0, newStored, w, h, bs, (bx, by) => changed[by * bx0 + bx]))
        );

        bool pow2 = IsPow2(w) && IsPow2(h);
        byte[] level = newStored;
        int lw = w,
            lh = h;
        for (int l = 1; l < original.Mips.Count; l++)
        {
            (level, lw, lh) = PremultipliedHalving.Halve(level, lw, lh);
            var m = original.Mips[l];
            if (m.Width != lw || m.Height != lh)
                throw new NotSupportedException($"Mip {l} is {m.Width} x {m.Height}; expected {lw} x {lh}.");
            int span = 1 << l;
            // Odd halving leaves no clean footprint, so a non-power-of-two page regenerates every lower level whole.
            result.Mips.Add(
                pow2
                    ? new KtexMip(
                        lw,
                        lh,
                        m.Pitch,
                        PatchLevel(
                            format,
                            m,
                            level,
                            lw,
                            lh,
                            bs,
                            (bx, by) => AnyChanged(changed, bx0, by0, bx * span, by * span, span)
                        )
                    )
                    : new KtexMip(lw, lh, KtexPixels.Pitch(format, lw), KtexPixels.EncodeStored(format, level, lw, lh))
            );
        }
        return result;
    }

    private static byte[] PatchLevel(
        KtexPixelFormat format,
        KtexMip mip,
        byte[] stored,
        int lw,
        int lh,
        int bs,
        Func<int, int, bool> isChanged
    )
    {
        byte[] data = (byte[])mip.Data.Clone();
        if (bs == 4)
        {
            int bw = (lw + 3) / 4,
                bh = (lh + 3) / 4,
                unit = format == KtexPixelFormat.Dxt1 ? 8 : 16;
            if (data.Length < bw * bh * unit)
                throw new NotSupportedException($"A {lw} x {lh} mip holds {data.Length} bytes, fewer than its blocks.");
            for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                if (!isChanged(bx, by))
                    continue;
                var dst = data.AsSpan((by * bw + bx) * unit, unit);
                if (format == KtexPixelFormat.Dxt1)
                    BlockCompression.EncodeBc1Block(stored, lw, lh, bx, by, dst);
                else
                    BlockCompression.EncodeBc3Block(stored, lw, lh, bx, by, dst);
            }
            return data;
        }
        int bpp = format == KtexPixelFormat.Rgba ? 4 : 3;
        // Same stride rule as KtexPixels.DecodeRaw, so a file with a short or zero pitch patches the rows it decodes.
        int stride = mip.Pitch >= lw * bpp ? mip.Pitch : lw * bpp;
        if (data.Length < stride * (lh - 1) + lw * bpp)
            throw new NotSupportedException($"A {lw} x {lh} mip holds {data.Length} bytes, fewer than its rows.");
        for (int y = 0; y < lh; y++)
        for (int x = 0; x < lw; x++)
        {
            if (!isChanged(x, y))
                continue;
            int s = (y * lw + x) * 4,
                d = y * stride + x * bpp;
            data[d] = stored[s];
            data[d + 1] = stored[s + 1];
            data[d + 2] = stored[s + 2];
            if (bpp == 4)
                data[d + 3] = stored[s + 3];
        }
        return data;
    }

    private static bool AnyChanged(bool[] changed, int bx0, int by0, int x0, int y0, int span)
    {
        for (int y = y0; y < Math.Min(by0, y0 + span); y++)
        for (int x = x0; x < Math.Min(bx0, x0 + span); x++)
            if (changed[y * bx0 + x])
                return true;
        return false;
    }

    private static bool IsPow2(int v) => v > 0 && (v & (v - 1)) == 0;
}
