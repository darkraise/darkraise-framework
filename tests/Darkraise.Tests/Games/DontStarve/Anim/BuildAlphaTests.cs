namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;

public class BuildAlphaTests
{
    [Fact]
    public void ToStraight_DividesColourByAlpha_ClampsColourOverAlpha_AndLeavesTheInputAlone()
    {
        byte[] stored = [200, 100, 50, 100, 10, 20, 30, 255, 9, 9, 9, 0];
        byte[] copy = (byte[])stored.Clone();

        byte[] straight = BuildAlpha.ToStraight(stored);

        Assert.Equal(new byte[] { 255, 255, 128, 100, 10, 20, 30, 255, 9, 9, 9, 0 }, straight);
        Assert.Equal(copy, stored);
    }

    [Fact]
    public void ToStraight_MatchesTheKtexStraightDecode()
    {
        byte[] px = [200, 100, 50, 255, 60, 30, 10, 128, 0, 0, 0, 0, 255, 255, 255, 255];
        var file = KtexFile.FromLevels(KtexPixelFormat.Rgba, [new KtexLevel(2, 2, px)]);
        Assert.Equal(file.Decode(0, KtexAlpha.Straight), BuildAlpha.ToStraight(file.Decode(0, KtexAlpha.Premultiplied)));
    }

    [Fact]
    public void BothConversions_RejectBytesThatAreNotWholePixels()
    {
        Assert.Throws<ArgumentException>(() => BuildAlpha.ToStraight([1, 2, 3]));
        Assert.Throws<ArgumentException>(() => BuildAlpha.MergeStraight([1, 2, 3], null));
    }

    [Fact]
    public void MergeStraight_WithoutAStoredFrame_PremultipliesEveryPixel()
    {
        byte[] straight = [200, 100, 50, 100, 1, 2, 3, 255, 200, 100, 50, 0];
        Assert.Equal(new byte[] { 78, 39, 20, 100, 1, 2, 3, 255, 0, 0, 0, 0 }, BuildAlpha.MergeStraight(straight, null));
    }

    [Fact]
    public void MergeStraight_KeepsTheStoredBytes_OfEveryPixelExportWouldHaveWritten()
    {
        // Pixel 0 holds a colour above its alpha, which the straight decode clamps.
        var stored = new FramePixels(2, 1, [200, 100, 50, 100, 10, 20, 30, 255]);
        byte[] exported = BuildAlpha.ToStraight(stored.Premultiplied);

        Assert.Equal(stored.Premultiplied, BuildAlpha.MergeStraight(exported, stored));
    }

    [Fact]
    public void MergeStraight_PremultipliesOnlyThePixelsTheUserChanged()
    {
        var stored = new FramePixels(2, 1, [200, 100, 50, 100, 10, 20, 30, 255]);
        byte[] edited = BuildAlpha.ToStraight(stored.Premultiplied);
        edited[4] = 99;

        Assert.Equal(new byte[] { 200, 100, 50, 100, 99, 20, 30, 255 }, BuildAlpha.MergeStraight(edited, stored));
    }

    [Fact]
    public void MergeStraight_IgnoresAStoredFrameOfAnotherSize()
    {
        var stored = new FramePixels(1, 1, [200, 100, 50, 100]);
        byte[] merged = BuildAlpha.MergeStraight([200, 100, 50, 100, 200, 100, 50, 100], stored);
        Assert.Equal(new byte[] { 78, 39, 20, 100, 78, 39, 20, 100 }, merged);
    }
}
