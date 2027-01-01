using Darkraise.Graphics;
using Darkraise.Graphics.Rasterization;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Tests.Graphics;

public sealed class CoverageRasterizerTests
{
    public static TheoryData<string> Scenes => [.. CoverageScene.All.Keys];

    [Theory]
    [MemberData(nameof(Scenes))]
    public void Coverage_is_FreeTypes(string name)
    {
        CoverageScene scene = CoverageScene.All[name];

        byte[] actual = Draw(scene.Outline, scene.Rule, new RectI(0, 0, scene.Width, scene.Height));

        AssertSame(scene.Expected, actual, scene.Width);
    }

    [Theory]
    [MemberData(nameof(Scenes))]
    public void A_clip_shows_the_same_coverage_as_the_whole(string name)
    {
        CoverageScene scene = CoverageScene.All[name];
        var clip = new RectI(scene.Width / 3, scene.Height / 4, Math.Max(1, scene.Width / 2), Math.Max(1, scene.Height / 3));

        byte[] actual = Draw(scene.Outline, scene.Rule, clip);

        byte[] expected = new byte[clip.Width * clip.Height];
        for (int y = 0; y < clip.Height; y++)
            scene.Expected.AsSpan(((clip.Y + y) * scene.Width) + clip.X, clip.Width).CopyTo(expected.AsSpan(y * clip.Width));
        AssertSame(expected, actual, clip.Width);
    }

    [Fact]
    public void Most_scenes_cover_something() =>
        Assert.InRange(CoverageScene.All.Values.Count(scene => scene.Expected.Any(value => value != 0)), 75, 82);

    [Fact]
    public void A_shape_far_larger_than_the_clip_covers_it_at_no_cost()
    {
        GraphicsPath path = new PathBuilder()
            .MoveTo(-1e300, -1e12)
            .LineTo(1e300, -1e12)
            .CubicTo(1e14, 0, 1e13, 1e12, 1e12, 1e12)
            .LineTo(-1e18, 1e13)
            .ToPath();

        byte[] actual = Draw(path, FillRule.NonZero, new RectI(-20, 1000, 40, 30), new GraphicsLimits { MaxEdgePixels = 500 });

        Assert.All(actual, value => Assert.Equal(255, value));
    }

    [Fact]
    public void A_line_from_far_away_crosses_where_it_should()
    {
        // y = x below the diagonal, its ends far past the fixed-point range.
        GraphicsPath path = new PathBuilder().MoveTo(-1e9, -1e9).LineTo(1e9, 1e9).LineTo(-1e9, 1e9).ToPath();

        byte[] actual = Draw(path, FillRule.NonZero, new RectI(0, 0, 8, 8));

        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
                Assert.InRange(
                    actual[(y * 8) + x],
                    x > y ? 0
                        : x == y ? 126
                        : 255,
                    x > y ? 0
                        : x == y ? 129
                        : 255
                );
        }
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void A_segment_to_nowhere_is_left_out(double nowhere)
    {
        GraphicsPath path = new PathBuilder()
            .MoveTo(1, 1)
            .LineTo(3, 1)
            .LineTo(nowhere, 2)
            .QuadraticTo(nowhere, 0, 9, 9)
            .LineTo(3, 3)
            .LineTo(1, 3)
            .ToPath();

        byte[] actual = Draw(path, FillRule.NonZero, new RectI(0, 0, 4, 4));

        Assert.Equal<byte>([0, 0, 0, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 0, 0, 0], actual);
    }

    // Half of the first pixel and all of the second, many times over.
    [Theory]
    [InlineData(32_767)]
    [InlineData(32_768)]
    [InlineData(65_536)]
    public void Shapes_on_each_other_never_add_up_to_nothing(int count)
    {
        var path = new PathBuilder();
        for (int i = 0; i < count; i++)
            path.AddRectangle(new RectD(0.5, 0, 1.5, 1));

        Assert.Equal<byte>([255, 255, 0], Draw(path.ToPath(), FillRule.NonZero, new RectI(0, 0, 3, 1)));
    }

    [Fact]
    public void Too_many_points_are_refused()
    {
        var limits = new GraphicsLimits { MaxPathPoints = 8 };

        Assert.Throws<ImageLimitExceededException>(() =>
            Draw(GraphicsPath.Ellipse(new RectD(0, 0, 90, 90)), FillRule.NonZero, new RectI(0, 0, 100, 100), limits)
        );
    }

    [Fact]
    public void Too_many_crossed_pixels_are_refused()
    {
        var limits = new GraphicsLimits { MaxEdgePixels = 100 };

        Assert.Throws<ImageLimitExceededException>(() =>
            Draw(GraphicsPath.Ellipse(new RectD(0, 0, 90, 90)), FillRule.NonZero, new RectI(0, 0, 100, 100), limits)
        );
    }

    [Fact]
    public void Work_the_clip_hides_counts_too()
    {
        // One corner of each shape is in the clip and the rest of it to the right: curve pieces, then rows.
        GraphicsPath curve = new PathBuilder().MoveTo(5, 5).QuadraticTo(90_000, 0, 5, 9).ToPath();
        GraphicsPath edge = new PathBuilder().MoveTo(9, 0).LineTo(900_000, 1).LineTo(900_000, 5_000).ToPath();

        Assert.Throws<ImageLimitExceededException>(() =>
            Draw(curve, FillRule.NonZero, new RectI(0, 0, 10, 10), new GraphicsLimits { MaxPathPoints = 200 })
        );
        Assert.Throws<ImageLimitExceededException>(() =>
            Draw(edge, FillRule.NonZero, new RectI(0, 0, 10, 5_000), new GraphicsLimits { MaxEdgePixels = 2_000 })
        );
    }

    [Fact]
    public void A_cancelled_token_stops_the_drawing() =>
        Assert.Throws<OperationCanceledException>(() =>
            CoverageRasterizer.Draw(
                GraphicsPath.Ellipse(new RectD(0, 0, 9, 9)),
                Matrix3x2D.Identity,
                FillRule.NonZero,
                new RectI(0, 0, 9, 9),
                GraphicsLimits.Default,
                new CoverageImage(new RectI(0, 0, 9, 9)),
                new CancellationToken(true)
            )
        );

    private static byte[] Draw(GraphicsPath path, FillRule rule, RectI clip, GraphicsLimits? limits = null)
    {
        var sink = new CoverageImage(clip);
        CoverageRasterizer.Draw(
            path,
            Matrix3x2D.Identity,
            rule,
            clip,
            limits ?? GraphicsLimits.Default,
            sink,
            TestContext.Current.CancellationToken
        );
        return sink.Pixels;
    }

    private static void AssertSame(byte[] expected, byte[] actual, int width)
    {
        int at = expected.AsSpan().CommonPrefixLength(actual);
        Assert.True(
            at == expected.Length,
            at == expected.Length ? "" : $"({at % width}, {at / width}): expected {expected[at]}, found {actual[at]}"
        );
    }
}
