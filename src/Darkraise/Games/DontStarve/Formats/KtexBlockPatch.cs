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
            KtexPixelFormat.Dxt1 or KtexPixelFormat.Dxt3 or KtexPixelFormat.Dxt5 => 4,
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
            RequireHalvedGrid(l, m, lw, lh, bs);
            int span = 1 << l;
            // Odd halving leaves no clean footprint, so a non-power-of-two page regenerates every lower level whole.
            result.Mips.Add(
                pow2
                    ? new KtexMip(
                        m.Width,
                        m.Height,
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
                    : new KtexMip(m.Width, m.Height, KtexPixels.Pitch(format, lw), KtexPixels.EncodeStored(format, level, lw, lh))
            );
        }
        return result;
    }

    /// <summary>
    /// As <see cref="Apply(KtexFile, byte[])"/>, with the same output bytes, when every pixel <paramref name="newLevel0"/>
    /// changed lies inside <paramref name="dirty"/> (top-down level-0 rectangles): only the level-0 blocks inside them
    /// are decoded and compared, and only the blocks above a changed one are re-encoded. The mip chain is still halved
    /// whole, since a top mip pixel averages the whole page. <paramref name="changedBlocks"/> holds the re-encoded
    /// level-0 blocks by stored index (stored block row × blocks per row + column); it is null when the page is not a
    /// power-of-two DXT page, and then the whole-page Apply ran.
    /// </summary>
    public static KtexFile Apply(KtexFile original, byte[] newLevel0, IReadOnlyList<AtlasRect> dirty, out int[]? changedBlocks)
    {
        var format = original.Format;
        var m0 = original.Mips[0];
        int w = m0.Width,
            h = m0.Height;
        if (newLevel0.Length != w * h * 4)
            throw new ArgumentException($"Level 0 is {w} x {h}; got {newLevel0.Length} bytes.", nameof(newLevel0));
        if (!IsBlockFormat(format) || !IsPow2(w) || !IsPow2(h) || w < 4 || h < 4)
        {
            changedBlocks = null;
            return Apply(original, newLevel0);
        }
        int unit = BlockBytes(format),
            bw = w / 4,
            bh = h / 4;
        if (m0.Data.Length < bw * bh * unit)
            throw new NotSupportedException($"A {w} x {h} mip holds {m0.Data.Length} bytes, fewer than its blocks.");

        var seen = new bool[bw * bh];
        var changed = new List<int>();
        byte[] data0 = (byte[])m0.Data.Clone();
        Span<byte> oldBlock = stackalloc byte[64];
        Span<byte> newBlock = stackalloc byte[64];
        foreach (var r in dirty)
        {
            int x0 = Math.Max(0, r.X),
                x1 = (int)Math.Min(w, (long)r.X + r.Width),
                y0 = Math.Max(0, r.Y),
                y1 = (int)Math.Min(h, (long)r.Y + r.Height);
            if (x1 <= x0 || y1 <= y0)
                continue;
            // Top-down row y is stored row h - 1 - y.
            for (int by = (h - y1) / 4; by <= (h - 1 - y0) / 4; by++)
            for (int bx = x0 / 4; bx <= (x1 - 1) / 4; bx++)
            {
                int b = by * bw + bx;
                if (seen[b])
                    continue;
                seen[b] = true;
                var src = m0.Data.AsSpan(b * unit, unit);
                DecodeBlock(format, src, oldBlock);
                for (int py = 0; py < 4; py++)
                    newLevel0.AsSpan(((h - 1 - (by * 4 + py)) * w + bx * 4) * 4, 16).CopyTo(newBlock.Slice(py * 16, 16));
                if (oldBlock.SequenceEqual(newBlock))
                    continue;
                changed.Add(b);
                var dst = data0.AsSpan(b * unit, unit);
                EncodeBlock(format, newBlock, dst);
            }
        }
        changed.Sort();
        changedBlocks = [.. changed];

        var result = new KtexFile { Header = original.Header };
        result.Mips.Add(new KtexMip(w, h, m0.Pitch, data0));
        byte[] level = changed.Count > 0 ? KtexPixels.Flip(newLevel0, w, h) : [];
        int lw = w,
            lh = h;
        for (int l = 1; l < original.Mips.Count; l++)
        {
            var m = original.Mips[l];
            int pw = lw,
                ph = lh;
            lw = Math.Max(1, pw / 2);
            lh = Math.Max(1, ph / 2);
            RequireHalvedGrid(l, m, lw, lh, 4);
            byte[] data = (byte[])m.Data.Clone();
            if (changed.Count > 0)
            {
                (level, _, _) = PremultipliedHalving.Halve(level, pw, ph);
                int lbw = (lw + 3) / 4;
                if (data.Length < lbw * ((lh + 3) / 4) * unit)
                    throw new NotSupportedException($"A {lw} x {lh} mip holds {data.Length} bytes, fewer than its blocks.");
                foreach (int b in BlocksAbove(changed, bw, l, lbw))
                {
                    var dst = data.AsSpan(b * unit, unit);
                    EncodeBlock(format, level, lw, lh, b % lbw, b / lbw, dst);
                }
            }
            result.Mips.Add(new KtexMip(m.Width, m.Height, m.Pitch, data));
        }
        return result;
    }

    // A few vanilla pages store a mip a pixel off half the level above, with the bytes of the same block grid. Its
    // blocks patch as any other's, and the mip keeps the size it was stored with so the header stays as it was.
    private static void RequireHalvedGrid(int level, KtexMip mip, int lw, int lh, int bs)
    {
        if ((mip.Width + bs - 1) / bs != (lw + bs - 1) / bs || (mip.Height + bs - 1) / bs != (lh + bs - 1) / bs)
            throw new NotSupportedException($"Mip {level} is {mip.Width} x {mip.Height}; expected {lw} x {lh}.");
    }

    /// <summary>The level-<paramref name="level"/> blocks, ascending, whose level-0 footprint holds one of
    /// <paramref name="changed"/> (level-0 stored block indices on a page <paramref name="blocksPerRow"/> blocks wide).</summary>
    internal static SortedSet<int> BlocksAbove(IEnumerable<int> changed, int blocksPerRow, int level, int levelBlocksPerRow)
    {
        var above = new SortedSet<int>();
        foreach (int b in changed)
            above.Add((b / blocksPerRow >> level) * levelBlocksPerRow + (b % blocksPerRow >> level));
        return above;
    }

    /// <summary>Decodes the given level-0 blocks (stored indices, as <see cref="Apply(KtexFile, byte[], IReadOnlyList{AtlasRect}, out int[])"/>
    /// reports them) of a power-of-two DXT page into <paramref name="topDownLevel0"/>, the page's level 0 as
    /// <see cref="KtexFile.Decode(int, KtexAlpha)"/> returns it with premultiplied alpha.</summary>
    public static void DecodeBlocks(KtexFile file, IEnumerable<int> blocks, byte[] topDownLevel0)
    {
        var m0 = file.Mips[0];
        int w = m0.Width,
            h = m0.Height,
            bw = w / 4;
        if (!IsBlockFormat(file.Format) || w % 4 != 0 || h % 4 != 0)
            throw new NotSupportedException(
                $"Only DXT pages with sides a multiple of 4 decode by block; this one is {file.Format} {w} x {h}."
            );
        if (topDownLevel0.Length != w * h * 4)
            throw new ArgumentException($"Level 0 is {w} x {h}; got {topDownLevel0.Length} bytes.", nameof(topDownLevel0));
        int unit = BlockBytes(file.Format);
        Span<byte> block = stackalloc byte[64];
        foreach (int b in blocks)
        {
            var src = m0.Data.AsSpan(b * unit, unit);
            DecodeBlock(file.Format, src, block);
            int bx = b % bw,
                by = b / bw;
            for (int py = 0; py < 4; py++)
                block.Slice(py * 16, 16).CopyTo(topDownLevel0.AsSpan(((h - 1 - (by * 4 + py)) * w + bx * 4) * 4, 16));
        }
    }

    private static bool IsBlockFormat(KtexPixelFormat format) =>
        format is KtexPixelFormat.Dxt1 or KtexPixelFormat.Dxt3 or KtexPixelFormat.Dxt5;

    private static int BlockBytes(KtexPixelFormat format) => format == KtexPixelFormat.Dxt1 ? 8 : 16;

    private static void DecodeBlock(KtexPixelFormat format, ReadOnlySpan<byte> src, Span<byte> rgba64)
    {
        if (format == KtexPixelFormat.Dxt1)
            BlockCompression.DecodeBc1Block(src, rgba64);
        else if (format == KtexPixelFormat.Dxt3)
            BlockCompression.DecodeBc2Block(src, rgba64);
        else
            BlockCompression.DecodeBc3Block(src, rgba64);
    }

    private static void EncodeBlock(KtexPixelFormat format, ReadOnlySpan<byte> block64, Span<byte> dst)
    {
        if (format == KtexPixelFormat.Dxt1)
            BlockCompression.EncodeBc1Block(block64, dst);
        else if (format == KtexPixelFormat.Dxt3)
            BlockCompression.EncodeBc2Block(block64, dst);
        else
            BlockCompression.EncodeBc3Block(block64, dst);
    }

    private static void EncodeBlock(KtexPixelFormat format, byte[] rgba, int width, int height, int gx, int gy, Span<byte> dst)
    {
        if (format == KtexPixelFormat.Dxt1)
            BlockCompression.EncodeBc1Block(rgba, width, height, gx, gy, dst);
        else if (format == KtexPixelFormat.Dxt3)
            BlockCompression.EncodeBc2Block(rgba, width, height, gx, gy, dst);
        else
            BlockCompression.EncodeBc3Block(rgba, width, height, gx, gy, dst);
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
                unit = BlockBytes(format);
            if (data.Length < bw * bh * unit)
                throw new NotSupportedException($"A {lw} x {lh} mip holds {data.Length} bytes, fewer than its blocks.");
            for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                if (!isChanged(bx, by))
                    continue;
                var dst = data.AsSpan((by * bw + bx) * unit, unit);
                EncodeBlock(format, stored, lw, lh, bx, by, dst);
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
