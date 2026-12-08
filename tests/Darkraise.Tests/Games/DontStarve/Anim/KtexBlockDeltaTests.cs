namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Formats;

public class KtexBlockDeltaTests
{
    private static KtexFile Source(KtexPixelFormat format, int size = 64, int mips = 4) =>
        KtexFile.Parse(KtexEncoder.Encode(KtexFileTests.Noise(size, size, 7), size, size, format, mips));

    private static KtexFile Edit(KtexFile file, int x, int y, int w, int h)
    {
        int width = file.Mips[0].Width;
        byte[] level0 = file.Decode(0, KtexAlpha.Premultiplied);
        for (int yy = y; yy < y + h; yy++)
        for (int xx = x; xx < x + w; xx++)
            level0.AsSpan((yy * width + xx) * 4, 4).Fill(255);
        return KtexBlockPatch.Apply(file, level0);
    }

    private static int DifferingUnits(KtexFile a, KtexFile b, int unit)
    {
        int count = 0;
        for (int level = 0; level < a.Mips.Count; level++)
        {
            byte[] x = a.Mips[level].Data,
                y = b.Mips[level].Data;
            for (int o = 0; o < x.Length; o += unit)
                if (!x.AsSpan(o, unit).SequenceEqual(y.AsSpan(o, unit)))
                    count++;
        }
        return count;
    }

    [Theory]
    [InlineData(KtexPixelFormat.Dxt5, 16)]
    [InlineData(KtexPixelFormat.Dxt1, 8)]
    [InlineData(KtexPixelFormat.Rgba, 4)]
    public void Apply_ForwardAndReverse_ReproduceTheExactFiles(KtexPixelFormat format, int unit)
    {
        var before = Source(format);
        var after = Edit(before, 20, 20, 8, 8);
        byte[] beforeBytes = before.ToBytes(),
            afterBytes = after.ToBytes();

        var delta = KtexBlockDelta.Diff(before, after);

        Assert.Equal(afterBytes, delta.Apply(before, reverse: false).ToBytes());
        Assert.Equal(beforeBytes, delta.Apply(after, reverse: true).ToBytes());
        Assert.Equal(beforeBytes, before.ToBytes());
        Assert.Equal(afterBytes, after.ToBytes());
        Assert.Equal(2L * unit * DifferingUnits(before, after, unit), delta.Bytes);
    }

    [Theory]
    [InlineData(KtexPixelFormat.Dxt5)]
    [InlineData(KtexPixelFormat.Dxt1)]
    public void Diff_FromTheChangedBlocks_EqualsTheWholeFileDiff(KtexPixelFormat format)
    {
        var before = KtexFile.Parse(KtexEncoder.Encode(KtexFileTests.Noise(64, 32, 7), 64, 32, format, 7));
        byte[] level0 = before.Decode(0, KtexAlpha.Premultiplied);
        for (int y = 20; y < 26; y++)
        for (int x = 9; x < 30; x++)
            level0.AsSpan((y * 64 + x) * 4, 4).Fill(255);
        var after = KtexBlockPatch.Apply(before, level0, [new AtlasRect(8, 18, 24, 10)], out int[]? blocks);

        var whole = KtexBlockDelta.Diff(before, after);
        var local = KtexBlockDelta.Diff(before, after, blocks!);

        Assert.Equal(whole.Bytes, local.Bytes);
        Assert.Equal(after.ToBytes(), local.Apply(before, reverse: false).ToBytes());
        Assert.Equal(before.ToBytes(), local.Apply(after, reverse: true).ToBytes());
    }

    [Fact]
    public void Diff_HoldsOnlyTheChangedBlocks()
    {
        var before = Source(KtexPixelFormat.Dxt5, 128, 6);
        var delta = KtexBlockDelta.Diff(before, Edit(before, 20, 20, 8, 8));
        long page = before.Mips.Sum(m => (long)m.Data.Length);
        Assert.InRange(delta.Bytes, 1, page / 10);
    }

    [Fact]
    public void IdenticalFiles_GiveAnEmptyDelta()
    {
        var file = Source(KtexPixelFormat.Dxt5);
        var delta = KtexBlockDelta.Diff(file, KtexFile.Parse(file.ToBytes()));
        Assert.Equal(0L, delta.Bytes);
        Assert.Equal(file.ToBytes(), delta.Apply(file, reverse: false).ToBytes());
    }

    [Fact]
    public void TwoDeltas_UndoAndRedoInOrder()
    {
        var original = Source(KtexPixelFormat.Dxt5);
        var middle = Edit(original, 4, 4, 8, 8);
        var last = Edit(middle, 40, 36, 12, 8);
        var first = KtexBlockDelta.Diff(original, middle);
        var second = KtexBlockDelta.Diff(middle, last);

        var undone = first.Apply(second.Apply(last, reverse: true), reverse: true);
        Assert.Equal(original.ToBytes(), undone.ToBytes());

        var redone = second.Apply(first.Apply(undone, reverse: false), reverse: false);
        Assert.Equal(last.ToBytes(), redone.ToBytes());
    }

    [Fact]
    public void Diff_RejectsFilesOfDifferentShapes_AndApplyRejectsAFileThatIsNotTheExpectedOne()
    {
        var before = Source(KtexPixelFormat.Dxt5);
        var after = Edit(before, 20, 20, 8, 8);
        Assert.ThrowsAny<ArgumentException>(() => KtexBlockDelta.Diff(before, Source(KtexPixelFormat.Dxt5, 32)));
        Assert.ThrowsAny<ArgumentException>(() => KtexBlockDelta.Diff(before, Source(KtexPixelFormat.Dxt5, 64, 3)));

        var delta = KtexBlockDelta.Diff(before, after);
        Assert.Throws<InvalidOperationException>(() => delta.Apply(after, reverse: false));
        Assert.Throws<InvalidOperationException>(() => delta.Apply(before, reverse: true));
    }

    [Fact]
    public void Dxt3_block_diff_equals_the_whole_diff()
    {
        var (page, edit) = KtexBlockPatchTests.Dxt3PageAndEdit();
        var patched = KtexBlockPatch.Apply(page, edit, [KtexBlockPatchTests.Dxt3EditRect], out int[]? changedBlocks);

        byte[] fromBlocks = KtexBlockDelta.Diff(page, patched, changedBlocks!).Apply(page, reverse: false).ToBytes();
        byte[] fromWhole = KtexBlockDelta.Diff(page, patched).Apply(page, reverse: false).ToBytes();

        Assert.Equal(fromWhole, fromBlocks);
        Assert.Equal(patched.ToBytes(), fromBlocks);
        Assert.NotEqual(page.ToBytes(), fromBlocks);
    }
}
