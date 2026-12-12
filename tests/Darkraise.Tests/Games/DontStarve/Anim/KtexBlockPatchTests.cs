namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Formats;

public class KtexBlockPatchTests
{
    private static (KtexFile Original, byte[] Edited, bool[] ChangedStored) Edit(
        int w,
        int h,
        KtexPixelFormat format,
        int mips,
        params (int X, int Y, int W, int H)[] rects
    )
    {
        var original = KtexFile.Parse(KtexEncoder.Encode(KtexFileTests.Noise(w, h, 4), w, h, format, mips));
        byte[] edited = original.Decode(0, KtexAlpha.Premultiplied);
        int bs = format is KtexPixelFormat.Rgba ? 1 : 4,
            bx0 = (w + bs - 1) / bs;
        var changed = new bool[bx0 * ((h + bs - 1) / bs)];
        foreach (var r in rects)
            for (int y = r.Y; y < r.Y + r.H; y++)
            for (int x = r.X; x < r.X + r.W; x++)
            {
                edited.AsSpan((y * w + x) * 4, 4).Fill(255);
                int storedY = h - 1 - y;
                changed[storedY / bs * bx0 + x / bs] = true;
            }
        return (original, edited, changed);
    }

    internal static readonly AtlasRect Dxt3EditRect = new(8, 8, 8, 8);

    internal static (KtexFile Page, byte[] Edit) Dxt3PageAndEdit()
    {
        var page = KtexFile.Parse(KtexEncoder.Encode(KtexFileTests.Noise(64, 64, 4), 64, 64, KtexPixelFormat.Dxt3, mipCount: 7));
        byte[] edit = page.Decode(0, KtexAlpha.Premultiplied);
        for (int y = Dxt3EditRect.Y; y < Dxt3EditRect.Y + Dxt3EditRect.Height; y++)
        for (int x = Dxt3EditRect.X; x < Dxt3EditRect.X + Dxt3EditRect.Width; x++)
        for (int c = 0; c < 4; c++)
            edit[(y * 64 + x) * 4 + c] ^= 0x80;
        return (page, edit);
    }

    internal static void AssertUntouchedBlocksKept(
        KtexFile original,
        KtexFile patched,
        bool[] changed,
        int w,
        int h,
        bool everyMip
    )
    {
        int bs = original.Format is KtexPixelFormat.Rgba ? 1 : 4,
            unit = original.Format switch
            {
                KtexPixelFormat.Dxt1 => 8,
                KtexPixelFormat.Dxt5 => 16,
                _ => 4,
            };
        int bx0 = (w + bs - 1) / bs,
            by0 = (h + bs - 1) / bs;
        for (int level = 0; level < (everyMip ? original.Mips.Count : 1); level++)
        {
            var o = original.Mips[level];
            int span = 1 << level,
                bw = (o.Width + bs - 1) / bs,
                bh = (o.Height + bs - 1) / bs;
            for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                bool touched = false;
                for (int y = by * span; y < Math.Min(by0, (by + 1) * span); y++)
                for (int x = bx * span; x < Math.Min(bx0, (bx + 1) * span); x++)
                    touched |= changed[y * bx0 + x];
                if (touched)
                    continue;
                int offset = bs == 1 ? by * o.Pitch + bx * unit : (by * bw + bx) * unit;
                Assert.True(
                    o.Data.AsSpan(offset, unit).SequenceEqual(patched.Mips[level].Data.AsSpan(offset, unit)),
                    $"level {level} block {bx},{by} changed"
                );
            }
        }
    }

    [Theory]
    [InlineData(KtexPixelFormat.Dxt5)]
    [InlineData(KtexPixelFormat.Dxt1)]
    [InlineData(KtexPixelFormat.Rgba)]
    public void PowerOfTwoPage_KeepsEveryUntouchedBlockAtEveryMip(KtexPixelFormat format)
    {
        var (original, edited, changed) = Edit(32, 32, format, 6, (5, 9, 8, 6), (24, 0, 4, 4));
        var patched = KtexBlockPatch.Apply(original, edited);
        Assert.Equal(original.Mips.Count, patched.Mips.Count);
        AssertUntouchedBlocksKept(original, patched, changed, 32, 32, everyMip: true);
    }

    [Fact]
    public void Height4nPlus2_KeepsLevel0Blocks_RegeneratesLowerLevels()
    {
        var (original, edited, changed) = Edit(32, 30, KtexPixelFormat.Dxt5, 2, (3, 3, 2, 2));
        var patched = KtexBlockPatch.Apply(original, edited);
        AssertUntouchedBlocksKept(original, patched, changed, 32, 30, everyMip: false);
        var (half, hw, hh) = PremultipliedHalving.Halve(KtexPixels.Flip(edited, 32, 30), 32, 30);
        Assert.Equal((16, 15), (hw, hh));
        Assert.Equal(KtexPixels.EncodeStored(KtexPixelFormat.Dxt5, half, hw, hh), patched.Mips[1].Data);
    }

    [Fact]
    public void ChangedBlocks_DecodeToTheNewPixels_InEveryRectangle()
    {
        var (original, edited, _) = Edit(32, 32, KtexPixelFormat.Dxt5, 1, (4, 4, 8, 8), (20, 16, 4, 12));
        byte[] decoded = KtexBlockPatch.Apply(original, edited).Decode(0, KtexAlpha.Premultiplied);
        foreach (var (rx, ry, rw, rh) in new[] { (4, 4, 8, 8), (20, 16, 4, 12) })
            for (int y = ry; y < ry + rh; y++)
            for (int x = rx; x < rx + rw; x++)
            for (int c = 0; c < 4; c++)
                Assert.InRange(decoded[(y * 32 + x) * 4 + c], 247, 255);
    }

    [Fact]
    public void PowerOfTwoPage_RebuildsTouchedBlocksOfTheLowerMips()
    {
        var (original, edited, changed) = Edit(32, 32, KtexPixelFormat.Dxt5, 6, (5, 9, 8, 6), (24, 0, 4, 4));
        var patched = KtexBlockPatch.Apply(original, edited);
        byte[] level = KtexPixels.Flip(edited, 32, 32);
        int w = 32,
            h = 32;
        for (int mip = 1; mip < original.Mips.Count; mip++)
        {
            (level, w, h) = PremultipliedHalving.Halve(level, w, h);
            byte[] expected = KtexPixels.EncodeStored(KtexPixelFormat.Dxt5, level, w, h);
            int span = 1 << mip,
                bw = (w + 3) / 4,
                bh = (h + 3) / 4,
                rebuilt = 0;
            for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                bool touched = false;
                for (int y = by * span; y < Math.Min(8, (by + 1) * span); y++)
                for (int x = bx * span; x < Math.Min(8, (bx + 1) * span); x++)
                    touched |= changed[y * 8 + x];
                if (!touched)
                    continue;
                rebuilt++;
                int offset = (by * bw + bx) * 16;
                Assert.True(
                    expected.AsSpan(offset, 16).SequenceEqual(patched.Mips[mip].Data.AsSpan(offset, 16)),
                    $"level {mip} block {bx},{by} was not rebuilt from the new pixels"
                );
            }
            Assert.True(rebuilt > 0, $"level {mip}: no touched block was checked");
        }
    }

    [Fact]
    public void Rgb_PatchedPixelsKeepTheirChannelOrder()
    {
        byte[] px = KtexFileTests.Noise(8, 8, 3);
        for (int i = 3; i < px.Length; i += 4)
            px[i] = 255;
        var original = KtexFile.FromLevels(KtexPixelFormat.Rgb, [new KtexLevel(8, 8, px)]);
        byte[] edited = (byte[])px.Clone();
        edited[(2 * 8 + 2) * 4] = 200;
        edited[(2 * 8 + 2) * 4 + 1] = 100;
        edited[(2 * 8 + 2) * 4 + 2] = 50;
        byte[] decoded = KtexBlockPatch.Apply(original, edited).Decode(0, KtexAlpha.Premultiplied);
        Assert.Equal(new byte[] { 200, 100, 50, 255 }, decoded.AsSpan((2 * 8 + 2) * 4, 4).ToArray());
        Assert.Equal(px.AsSpan(0, 4).ToArray(), decoded.AsSpan(0, 4).ToArray());
    }

    [Theory]
    [InlineData(KtexPixelFormat.Dxt5, 64, 64)]
    [InlineData(KtexPixelFormat.Dxt5, 64, 16)]
    [InlineData(KtexPixelFormat.Dxt1, 32, 64)]
    public void RectOverload_GivesTheWholePageBytes_AndNamesTheChangedBlocks(KtexPixelFormat format, int w, int h)
    {
        int mips = (int)Math.Log2(Math.Max(w, h)) + 1;
        var (original, edited, changed) = Edit(w, h, format, mips, (5, 9, 8, 6), (w - 4, 0, 4, 4));
        // Wider than the edits and overlapping, as the editor's frame rectangles are.
        AtlasRect[] dirty = [new(2, 6, 14, 12), new(4, 8, 4, 4), new(w - 8, 0, 8, 8)];

        var whole = KtexBlockPatch.Apply(original, edited);
        var local = KtexBlockPatch.Apply(original, edited, dirty, out int[]? blocks);

        Assert.Equal(whole.ToBytes(), local.ToBytes());
        Assert.NotNull(blocks);
        var expected = Enumerable.Range(0, changed.Length).Where(i => changed[i]).ToArray();
        Assert.Equal(expected, blocks);
    }

    [Fact]
    public void RectOverload_WithNothingChanged_KeepsEveryByte()
    {
        var original = KtexFile.Parse(KtexEncoder.Encode(KtexFileTests.Noise(32, 32, 4), 32, 32, KtexPixelFormat.Dxt5, 6));
        byte[] same = original.Decode(0, KtexAlpha.Premultiplied);

        var local = KtexBlockPatch.Apply(original, same, [new AtlasRect(0, 0, 32, 32)], out int[]? blocks);

        Assert.Equal(original.ToBytes(), local.ToBytes());
        Assert.Empty(blocks!);
    }

    [Theory]
    [InlineData(KtexPixelFormat.Rgba, 32, 32)]
    [InlineData(KtexPixelFormat.Dxt5, 48, 32)]
    public void RectOverload_OffThePowerOfTwoDxtPath_RunsTheWholePageApply(KtexPixelFormat format, int w, int h)
    {
        var (original, edited, _) = Edit(w, h, format, 3, (5, 9, 8, 6));

        var local = KtexBlockPatch.Apply(original, edited, [new AtlasRect(5, 9, 8, 6)], out int[]? blocks);

        Assert.Null(blocks);
        Assert.Equal(KtexBlockPatch.Apply(original, edited).ToBytes(), local.ToBytes());
    }

    private static KtexFile WithStoredSize(KtexFile file, int level, int width, int height)
    {
        var copy = new KtexFile { Header = file.Header };
        for (int l = 0; l < file.Mips.Count; l++)
            copy.Mips.Add(l == level ? file.Mips[l] with { Width = width, Height = height } : file.Mips[l]);
        return copy;
    }

    // Four vanilla menu pages (dst_menu_moonstorm_background, dst_menu_moonstorm_foreground and both of dst_menu_wanda)
    // store a mip one pixel off half the level above, with the bytes of the same 4 x 4 block grid.
    [Theory]
    [InlineData(64, 64, 1, 31, 31)]
    [InlineData(64, 32, 1, 32, 15)]
    [InlineData(64, 32, 2, 15, 8)]
    [InlineData(64, 32, 5, 2, 2)]
    [InlineData(48, 32, 1, 23, 15)]
    public void MipStoredOffByAPixelOnTheSameBlockGrid_PatchesAsTheRegularPage_AndKeepsItsStoredSize(
        int w,
        int h,
        int level,
        int storedW,
        int storedH
    )
    {
        int mips = (int)Math.Log2(Math.Max(w, h)) + 1;
        var (regular, edited, _) = Edit(w, h, KtexPixelFormat.Dxt5, mips, (5, 9, 8, 6), (w - 4, 0, 4, 4));
        var odd = WithStoredSize(regular, level, storedW, storedH);
        byte[] expected = WithStoredSize(KtexBlockPatch.Apply(regular, edited), level, storedW, storedH).ToBytes();

        Assert.Equal(expected, KtexBlockPatch.Apply(odd, edited).ToBytes());
        Assert.Equal(expected, KtexBlockPatch.Apply(odd, edited, [new AtlasRect(0, 0, w, h)], out _).ToBytes());
    }

    [Theory]
    [InlineData(KtexPixelFormat.Dxt5, 28, 28)]
    [InlineData(KtexPixelFormat.Rgba, 31, 31)]
    public void MipOffTheHalvedBlockGrid_IsRefused(KtexPixelFormat format, int storedW, int storedH)
    {
        var (regular, edited, _) = Edit(64, 64, format, 7, (5, 9, 8, 6));
        var odd = WithStoredSize(regular, 1, storedW, storedH);

        Assert.Throws<NotSupportedException>(() => KtexBlockPatch.Apply(odd, edited));
        Assert.Throws<NotSupportedException>(() => KtexBlockPatch.Apply(odd, edited, [new AtlasRect(0, 0, 64, 64)], out _));
    }

    [Fact]
    public void DecodeBlocks_BringsAnEditedLevelToThePatchedFilesDecode()
    {
        var (original, edited, _) = Edit(64, 32, KtexPixelFormat.Dxt5, 7, (5, 9, 8, 6), (60, 0, 4, 4));
        var patched = KtexBlockPatch.Apply(
            original,
            edited,
            [new AtlasRect(5, 9, 8, 6), new AtlasRect(60, 0, 4, 4)],
            out int[]? blocks
        );

        byte[] view = (byte[])edited.Clone();
        KtexBlockPatch.DecodeBlocks(patched, blocks!, view);

        Assert.Equal(patched.Decode(0, KtexAlpha.Premultiplied), view);
    }

    [Theory]
    [InlineData(16, 16)]
    [InlineData(8, 2)]
    [InlineData(7, 5)]
    [InlineData(2, 1)]
    [InlineData(1, 4)]
    public void Halve_MatchesTheClampingBoxAverage(int w, int h)
    {
        byte[] rgba = KtexFileTests.Noise(w, h, 9);
        var (halved, hw, hh) = PremultipliedHalving.Halve(rgba, w, h);
        Assert.Equal((Math.Max(1, w / 2), Math.Max(1, h / 2)), (hw, hh));
        for (int y = 0; y < hh; y++)
        for (int x = 0; x < hw; x++)
        for (int c = 0; c < 4; c++)
        {
            int sum = 0;
            for (int dy = 0; dy < 2; dy++)
            for (int dx = 0; dx < 2; dx++)
                sum += rgba[(Math.Min(h - 1, y * 2 + dy) * w + Math.Min(w - 1, x * 2 + dx)) * 4 + c];
            Assert.Equal((byte)((sum + 2) / 4), halved[(y * hw + x) * 4 + c]);
        }
    }

    [Fact]
    public void Dxt3_changed_blocks_decode_to_the_new_pixels()
    {
        var (page, _) = Dxt3PageAndEdit();
        byte[] colour = [200, 100, 50, 255];
        byte[] edit = page.Decode(0, KtexAlpha.Premultiplied);
        for (int y = Dxt3EditRect.Y; y < Dxt3EditRect.Y + Dxt3EditRect.Height; y++)
        for (int x = Dxt3EditRect.X; x < Dxt3EditRect.X + Dxt3EditRect.Width; x++)
            colour.CopyTo(edit, (y * 64 + x) * 4);

        byte[] decoded = KtexBlockPatch.Apply(page, edit, [Dxt3EditRect], out _).Decode(0, KtexAlpha.Premultiplied);

        for (int y = Dxt3EditRect.Y; y < Dxt3EditRect.Y + Dxt3EditRect.Height; y++)
        for (int x = Dxt3EditRect.X; x < Dxt3EditRect.X + Dxt3EditRect.Width; x++)
        {
            int at = (y * 64 + x) * 4;
            for (int c = 0; c < 3; c++)
                Assert.InRange(decoded[at + c], colour[c] - 8, colour[c] + 8);
            Assert.Equal(255, decoded[at + 3]);
        }
    }

    [Fact]
    public void Dxt3_page_patches_block_by_block()
    {
        var (page, edit) = Dxt3PageAndEdit();
        Assert.Equal(7, page.Mips.Count);
        byte[] oldLevel0 = page.Decode(0, KtexAlpha.Premultiplied);

        var whole = KtexBlockPatch.Apply(page, edit);
        var patched = KtexBlockPatch.Apply(page, edit, [Dxt3EditRect], out int[]? reported);

        Assert.Equal(whole.ToBytes(), patched.ToBytes());
        Assert.NotNull(reported);
        int[] changedBlocks = reported!;
        Assert.Equal([194, 195, 210, 211], changedBlocks);
        for (int level = 0; level < page.Mips.Count; level++)
        {
            var before = page.Mips[level];
            var after = patched.Mips[level];
            int blocksPerRow = (before.Width + 3) / 4;
            var touched = level == 0 ? [.. changedBlocks] : KtexBlockPatch.BlocksAbove(changedBlocks, 16, level, blocksPerRow);
            Assert.Equal(before.Data.Length, after.Data.Length);
            for (int b = 0; b < before.Data.Length / 16; b++)
                if (!touched.Contains(b))
                    Assert.True(
                        before.Data.AsSpan(b * 16, 16).SequenceEqual(after.Data.AsSpan(b * 16, 16)),
                        $"level {level} block {b} changed"
                    );
        }
        Assert.False(page.Mips[0].Data.AsSpan(194 * 16, 16).SequenceEqual(patched.Mips[0].Data.AsSpan(194 * 16, 16)));

        KtexBlockPatch.DecodeBlocks(patched, changedBlocks, oldLevel0);

        Assert.Equal(patched.Decode(0, KtexAlpha.Premultiplied), oldLevel0);
    }

    [Theory]
    [InlineData(3u)]
    [InlineData(7u)]
    public void Unpatchable_formats_are_still_refused(uint formatNumber)
    {
        var page = new KtexFile { Header = (formatNumber << 4) | (1u << 9) | (1u << 13) };
        page.Mips.Add(new KtexMip(4, 4, 16, new byte[64]));

        Assert.Throws<NotSupportedException>(() => KtexBlockPatch.Apply(page, new byte[64]));
    }
}
