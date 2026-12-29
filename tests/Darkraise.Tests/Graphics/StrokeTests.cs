using Darkraise.Graphics;
using Darkraise.Graphics.Rasterization;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Tests.Graphics;

public sealed class StrokeTests
{
    public static TheoryData<string> Scenes => [.. StrokeScene.All.Keys];

    // Both outlines may be a sixteenth of a pixel off, which is 16 levels.
    [Theory]
    [MemberData(nameof(Scenes))]
    public void A_stroke_covers_what_Skias_does(string name)
    {
        StrokeScene scene = StrokeScene.All[name];

        byte[] actual = Fill(scene.Pen.GetOutline(scene.Outline, scene.Matrix), scene.Width, scene.Height);

        int worst = 0,
            at = 0;
        long sum = 0;
        for (int i = 0; i < actual.Length; i++)
        {
            int difference = Math.Abs(actual[i] - scene.Expected[i]);
            sum += difference;
            if (difference > worst)
                (worst, at) = (difference, i);
        }

        Assert.True(
            worst <= 20 && sum < actual.Length * 0.25,
            $"worst {worst} at ({at % scene.Width}, {at / scene.Width}): expected {scene.Expected[at]}, found {actual[at]}; "
                + $"mean {(double)sum / actual.Length:F3}"
        );
    }

    [Fact]
    public void A_zero_width_is_one_pixel_at_every_scale()
    {
        GraphicsPath line = new PathBuilder().MoveTo(0, 0.5).LineTo(1, 0.5).ToPath();

        RectD bounds = new Stroke(0).GetOutline(line, new Matrix3x2D(200, 0, 0, 7, 0, 0)).GetControlBounds();

        Assert.Equal(new RectD(0, 3, 200, 1), bounds);
    }

    [Fact]
    public void A_clipped_miter_ends_at_the_limit()
    {
        // A right angle at (10, 10) pointing to the right and up; its miter is 1.41 widths long.
        GraphicsPath corner = new PathBuilder().MoveTo(0, 10).LineTo(10, 10).LineTo(10, 20).ToPath();

        GraphicsPath outline = new Stroke(4) { Join = LineJoin.MiterClip, MiterLimit = 1.2 }.GetOutline(
            corner,
            Matrix3x2D.Identity
        );

        double furthest = 0;
        foreach (PointD point in outline.Points)
            furthest = Math.Max(furthest, (point.X - 10 + 10 - point.Y) / Math.Sqrt(2));
        Assert.Equal(1.2 * 2, furthest, 1e-9);
    }

    [Fact]
    public void A_dash_of_no_length_stands_across_the_line()
    {
        GraphicsPath diagonal = new PathBuilder().MoveTo(0, 0).LineTo(30, 30).ToPath();

        GraphicsPath outline = new Stroke(2)
        {
            Cap = LineCap.Square,
            Dashes = [0, 1000],
            DashOffset = 990,
        }.GetOutline(diagonal, Matrix3x2D.Identity);

        // A square of side 2 around the point 10 along the diagonal, turned with it.
        double middle = 10 / Math.Sqrt(2),
            reach = Math.Sqrt(2);
        RectD bounds = outline.GetControlBounds();
        Assert.Equal(middle - reach, bounds.X, 0.01);
        Assert.Equal(middle + reach, bounds.Y + bounds.Height, 0.01);
        Assert.Equal(2 * reach, bounds.Width, 0.01);
    }

    [Fact]
    public void An_odd_count_of_dashes_is_used_twice_over()
    {
        GraphicsPath line = new PathBuilder().MoveTo(0, 0).LineTo(100, 0).ToPath();

        GraphicsPath odd = new Stroke(1) { Dashes = [5, 3, 1] }.GetOutline(line, Matrix3x2D.Identity);
        GraphicsPath even = new Stroke(1) { Dashes = [5, 3, 1, 5, 3, 1] }.GetOutline(line, Matrix3x2D.Identity);

        Assert.Equal(even.Points.ToArray(), odd.Points.ToArray());
    }

    [Theory]
    [InlineData(LineCap.Butt)]
    [InlineData(LineCap.Round)]
    [InlineData(LineCap.Square)]
    public void A_line_is_drawn_the_same_whether_another_follows_it(LineCap cap)
    {
        var builder = new PathBuilder();
        builder.MoveTo(3, 4);
        builder.LineTo(20, 9);
        var stroke = new Stroke(2) { Cap = cap };
        GraphicsPath alone = stroke.GetOutline(builder.ToPath(), Matrix3x2D.Identity);
        builder.MoveTo(40, 4);
        builder.LineTo(60, 9);

        GraphicsPath both = stroke.GetOutline(builder.ToPath(), Matrix3x2D.Identity);

        Assert.Equal(alone.Points.ToArray(), both.Points[..alone.Points.Length].ToArray());
    }

    [Fact]
    public void Dashes_of_zeros_are_a_solid_line()
    {
        GraphicsPath line = new PathBuilder().MoveTo(0, 0).LineTo(100, 0).ToPath();

        GraphicsPath outline = new Stroke(1) { Dashes = [0, 0] }.GetOutline(line, Matrix3x2D.Identity);

        Assert.Equal(new Stroke(1).GetOutline(line, Matrix3x2D.Identity).Points.ToArray(), outline.Points.ToArray());
    }

    [Theory]
    [InlineData(5.0)]
    [InlineData(0.0)]
    public void Dashes_outside_the_view_are_left_out_and_change_nothing_in_it(double width)
    {
        GraphicsPath line = new PathBuilder().MoveTo(-40_000, -39_990).LineTo(40_000, 40_010).LineTo(5, 40_000).ToPath();
        var stroke = new Stroke(width) { Dashes = [4, 3, 0, 3], Cap = LineCap.Round };
        var clip = new RectI(0, 0, 64, 64);

        GraphicsPath all = stroke.GetOutline(line, Matrix3x2D.Identity);
        GraphicsPath seen = stroke.GetOutline(
            line,
            Matrix3x2D.Identity,
            new GraphicsLimits { MaxPathPoints = 2_000 },
            new RectD(0, 0, 64, 64)
        );

        Assert.True(seen.Points.Length < all.Points.Length / 100);
        byte[] expected = Fill(all, clip.Width, clip.Height);
        Assert.Contains(expected, value => value != 0);
        byte[] actual = Fill(seen, clip.Width, clip.Height);
        for (int i = 0; i < expected.Length; i++)
            Assert.InRange(actual[i], expected[i] - 1, expected[i] + 1);
    }

    [Fact]
    public void Too_many_dashes_are_refused()
    {
        GraphicsPath line = new PathBuilder().MoveTo(0, 0).LineTo(1e9, 0).ToPath();

        Assert.Throws<ImageLimitExceededException>(() =>
            new Stroke(1) { Dashes = [1, 1] }.GetOutline(line, Matrix3x2D.Identity, new GraphicsLimits { MaxPathPoints = 10_000 })
        );
        Assert.Throws<ImageLimitExceededException>(() =>
            new Stroke(1) { Dashes = [1e-12, 1e-12] }.GetOutline(line, Matrix3x2D.Identity)
        );
    }

    [Fact]
    public void Curves_too_short_to_measure_count_too()
    {
        // Beside a line this long the curves add nothing to the length, and each is still cut into many pieces.
        var path = new PathBuilder().MoveTo(-1e25, 0).LineTo(0, 0);
        for (int i = 0; i < 50; i++)
            path.CubicTo(0, 1e5, 1e5, 1e5, 1e5, 0).CubicTo(1e5, -1e5, 0, -1e5, 0, 0);

        Assert.Throws<ImageLimitExceededException>(() =>
            new Stroke(1) { Dashes = [1e24, 1e24] }.GetOutline(
                path.ToPath(),
                Matrix3x2D.Identity,
                new GraphicsLimits { MaxPathPoints = 5_000 }
            )
        );
    }

    [Fact]
    public void The_pieces_of_all_contours_count()
    {
        var path = new PathBuilder();
        for (int i = 0; i < 100; i++)
            path.MoveTo(0, 0).CubicTo(0, 1e4, 1e4, 1e4, 1e4, 0);

        Assert.Throws<ImageLimitExceededException>(() =>
            new Stroke(1) { Dashes = [1e6, 1] }.GetOutline(
                path.ToPath(),
                Matrix3x2D.Identity,
                new GraphicsLimits { MaxPathPoints = 5_000 }
            )
        );
    }

    // Reading the rest of the run at every point of it would take minutes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_million_equal_points_are_one(bool leaves)
    {
        var many = new PathBuilder().MoveTo(5, 5);
        for (int i = 0; i < 1_000_000; i++)
            many.LineTo(5, 5);
        var one = new PathBuilder().MoveTo(5, 5).LineTo(5, 5);
        if (leaves)
        {
            many.LineTo(9, 5);
            one.LineTo(9, 5);
        }

        var stroke = new Stroke(2) { Cap = LineCap.Square };

        Assert.Equal(
            Fill(stroke.GetOutline(one.ToPath(), Matrix3x2D.Identity), 16, 16),
            Fill(stroke.GetOutline(many.ToPath(), Matrix3x2D.Identity), 16, 16)
        );
    }

    // The line leaves the view for good after more periods than can be counted one by one.
    [Theory]
    [InlineData(1e18, 1.0)]
    [InlineData(1e25, 3.0)]
    [InlineData(1e14, 1e-7)]
    public void A_line_past_all_counting_is_refused_or_ends(double length, double dash)
    {
        GraphicsPath line = new PathBuilder().MoveTo(-length, 5).LineTo(length, 5).ToPath();

        Exception? refused = Record.Exception(() =>
            new Stroke(1) { Dashes = [dash, dash] }.GetOutline(
                line,
                Matrix3x2D.Identity,
                new GraphicsLimits { MaxPathPoints = 10_000 },
                new RectD(0, 0, 64, 64)
            )
        );

        Assert.True(refused is null or ImageLimitExceededException, $"{refused}");
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(double.NaN, 0, 0, 1)]
    public void A_matrix_that_flattens_everything_draws_nothing(double m11, double m12, double m21, double m22)
    {
        GraphicsPath line = new PathBuilder().MoveTo(0, 0).LineTo(9, 9).ToPath();

        Assert.True(new Stroke(1).GetOutline(line, new Matrix3x2D(m11, m12, m21, m22, 0, 0)).IsEmpty);
    }

    [Fact]
    public void A_segment_to_nowhere_is_left_out()
    {
        GraphicsPath broken = new PathBuilder().MoveTo(0, 0).LineTo(9, 0).LineTo(double.NaN, 3).LineTo(9, 9).ToPath();
        GraphicsPath whole = new PathBuilder().MoveTo(0, 0).LineTo(9, 0).LineTo(9, 9).ToPath();

        foreach (Stroke stroke in (Stroke[])[new Stroke(2), new Stroke(2) { Dashes = [3, 2] }])
        {
            Assert.Equal(
                stroke.GetOutline(whole, Matrix3x2D.Identity).Points.ToArray(),
                stroke.GetOutline(broken, Matrix3x2D.Identity).Points.ToArray()
            );
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void A_pen_that_cannot_be_is_refused(double value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Stroke(value));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Stroke { MiterLimit = value });
        Assert.Throws<ArgumentOutOfRangeException>(() => new Stroke { Dashes = [1, value] });
        Assert.Throws<ArgumentOutOfRangeException>(() => new Stroke { DashOffset = double.NaN });
    }

    [Fact]
    public void Pens_with_the_same_dashes_are_equal()
    {
        var pen = new Stroke(2) { Dashes = [1, 2] };

        Assert.Equal(pen, new Stroke(2) { Dashes = [1, 2] });
        Assert.NotEqual(pen, pen with { Dashes = [1, 3] });
    }

    // Drawn at eight times the size and averaged, as the reference is, so that flattening the outline does not show.
    private static byte[] Fill(GraphicsPath path, int width, int height)
    {
        const int Scale = 8;
        var clip = new RectI(0, 0, width * Scale, height * Scale);
        var sink = new CoverageImage(clip);
        CoverageRasterizer.Draw(
            path,
            Matrix3x2D.Scale(Scale, Scale),
            FillRule.NonZero,
            clip,
            GraphicsLimits.Default,
            sink,
            TestContext.Current.CancellationToken
        );
        byte[] small = new byte[width * height];
        for (int i = 0; i < small.Length; i++)
        {
            int sum = 0;
            for (int y = 0; y < Scale; y++)
            {
                int row = (((i / width * Scale) + y) * clip.Width) + (i % width * Scale);
                foreach (byte value in sink.Pixels.AsSpan(row, Scale))
                    sum += value;
            }

            small[i] = (byte)((sum + (Scale * Scale / 2)) / (Scale * Scale));
        }

        return small;
    }
}
