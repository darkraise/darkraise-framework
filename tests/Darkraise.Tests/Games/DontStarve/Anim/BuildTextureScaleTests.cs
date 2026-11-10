namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;

public class BuildTextureScaleTests
{
    private const string SpreadReason =
        "This build's frames use different texture scales, so frames cannot be replaced or added.";

    private static readonly (int Width, int Height)?[] Page256 = [(256, 256)];

    // One frame per row; the row's page rectangle is PixelWidth x PixelHeight and its quad spans PixelWidth / Scale units.
    private static BuildFile Build(params (int PixelWidth, int PixelHeight, float Scale)[] rows)
    {
        var build = new BuildFile { Name = "t" };
        var symbol = BuildEditKit.NewSymbol(build, "s");
        uint number = 0;
        foreach (var (w, h, scale) in rows)
            BuildEditKit.AddFrame(
                build,
                symbol,
                number++,
                1,
                0,
                0,
                w / scale,
                h / scale,
                scale,
                new KitQuad(0, 256, 256, 0, 0, w, h)
            );
        return build;
    }

    [Fact]
    public void Measure_ScaleOneBuild_ReturnsOne()
    {
        var result = BuildTextureScale.Measure(Build((40, 30, 1f), (100, 80, 1f), (12, 12, 1f)), Page256);
        Assert.Equal(new BuildScaleResult(1f, null), result);
    }

    [Fact]
    public void Measure_UniformHalfScale_ReturnsHalf()
    {
        var result = BuildTextureScale.Measure(Build((20, 20, 0.5f), (60, 40, 0.5f), (11, 9, 0.5f)), Page256);
        Assert.Null(result.Reason);
        Assert.Equal(0.5f, result.Scale, 4);
    }

    [Fact]
    public void Measure_RoundsTheMedianToTheValueThatFitsEveryQuad()
    {
        (int W, int H, float Scale)[] rows = [(200, 150, 1f / 3), (300, 150, 1f / 3), (500, 150, 1f / 3)];
        var build = Build(rows);
        var result = BuildTextureScale.Measure(build, Page256);
        Assert.Null(result.Reason);
        Assert.Equal(0.3333f, result.Scale, 4);
        var frames = build.Symbols[0].Frames;
        for (int i = 0; i < rows.Length; i++)
            Assert.Equal(rows[i].W, (int)Math.Round(frames[i].Width * (double)result.Scale, MidpointRounding.AwayFromZero));
    }

    [Fact]
    public void Measure_PrefersTwoDecimalsWhenTheyStillFit()
    {
        var result = BuildTextureScale.Measure(Build((99, 60, 0.33f), (300, 100, 0.33f), (40, 40, 0.33f)), Page256);
        Assert.Null(result.Reason);
        Assert.Equal(0.33f, result.Scale, 4);
    }

    [Fact]
    public void Measure_ToleratesPageWidthsRoundedToWholePixels()
    {
        var result = BuildTextureScale.Measure(
            Build((50, 10, 50f / 99.6f), (51, 10, 51f / 101.4f), (50, 10, 50f / 100.2f)),
            Page256
        );
        Assert.Null(result.Reason);
        Assert.Equal(0.5f, result.Scale, 4);
    }

    [Fact]
    public void Measure_WhenNoScaleFitsEveryQuad_TakesTheLowestThatClipsNone()
    {
        // swapshoppe.zip's quads: machine (402 over 619, 482 over 742) caps the exact fit near 0.65024, fx_ray01 (113 over 173) needs 0.65029.
        (int W, int H, float Scale)[] rows = [(402, 10, 402f / 619), (482, 10, 482f / 742), (113, 10, 113f / 173)];
        var build = Build(rows);
        var result = BuildTextureScale.Measure(build, Page256);
        Assert.Null(result.Reason);
        Assert.Equal(0.6503f, result.Scale, 4);
        var frames = build.Symbols[0].Frames;
        for (int i = 0; i < rows.Length; i++)
            Assert.True((int)Math.Round(frames[i].Width * (double)result.Scale, MidpointRounding.AwayFromZero) >= rows[i].W);
    }

    [Fact]
    public void Measure_QuadsThatDisagree_GiveTheReasonAndScaleOne()
    {
        var result = BuildTextureScale.Measure(Build((100, 100, 1f), (50, 50, 0.5f)), Page256);
        Assert.Equal(new BuildScaleResult(1f, SpreadReason), result);
    }

    [Fact]
    public void Measure_IgnoresQuadsNarrowerThanEightUnits()
    {
        var result = BuildTextureScale.Measure(Build((3, 3, 1f), (40, 40, 0.5f)), Page256);
        Assert.Null(result.Reason);
        Assert.Equal(0.5f, result.Scale, 4);
    }

    [Fact]
    public void Measure_SkipsQuadsOnPagesWithoutASize_AndEmptyBuildsAreScaleOne()
    {
        var build = Build((40, 30, 0.5f));
        Assert.Equal(new BuildScaleResult(1f, null), BuildTextureScale.Measure(build, [null]));
        Assert.Equal(new BuildScaleResult(1f, null), BuildTextureScale.Measure(build, []));
        Assert.Equal(new BuildScaleResult(1f, null), BuildTextureScale.Measure(new BuildFile(), Page256));
    }
}
