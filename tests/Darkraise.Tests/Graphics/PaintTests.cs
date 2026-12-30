using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Tests.Graphics;

public sealed class PaintTests
{
    public static TheoryData<string> Scenes =>
        [.. PaintScene.All.Where(scene => scene.Value.Blend is null).Select(scene => scene.Key)];

    [Theory]
    [MemberData(nameof(Scenes))]
    public void A_paint_gives_Skias_colours(string name)
    {
        PaintScene scene = PaintScene.All[name];

        Vector4[] actual = Fill(scene.Paint, scene.Width, scene.Height);

        AssertColors(scene, actual);
    }

    internal static void AssertColors(PaintScene scene, ReadOnlySpan<Vector4> actual)
    {
        // Skia works in single precision, so a place on the edge between two colours may fall to the other side.
        int edges = 0;
        float worst = 0;
        string at = "";
        for (int k = 0; k < scene.Expected.Length / 4; k++)
        {
            ReadOnlySpan<ushort> e = scene.Expected.AsSpan(k * 4, 4);
            int i = (((k / scene.Width * 4) + 1) * scene.Width) + (k % scene.Width);
            Vector4 expected = new Vector4(e[0], e[1], e[2], e[3]) / 65535;
            Vector4 difference = Vector4.Abs(expected - actual[i]);
            float most = Math.Max(Math.Max(difference.X, difference.Y), Math.Max(difference.Z, difference.W));
            if (most <= 0.002f)
                continue;
            edges++;
            if (most > worst)
                (worst, at) = (most, $"({i % scene.Width}, {i / scene.Width}): expected {expected}, found {actual[i]}");
        }

        Assert.True(edges <= 2, $"{edges} pixels differ, worst at {at}");
    }

    // PDF 1.7, 8.7.4.5.4: the circles are painted one after another, so that of those through a point the last one shows.
    [Theory]
    [InlineData(GradientSpread.None, 0, 1)]
    [InlineData(GradientSpread.PadStart, -40, 1)]
    [InlineData(GradientSpread.PadEnd, 0, 40)]
    [InlineData(GradientSpread.Pad, -40, 40)]
    public void A_radial_gradient_paints_the_last_circle_through_a_point(GradientSpread spread, double first, double last)
    {
        GradientStop[] stops = [new(0, new Vector4(1, 0, 0, 1)), new(1, new Vector4(0, 0, 1, 1))];
        foreach ((PointD c0, double r0, PointD c1, double r1) in Circles)
        {
            Vector4[] actual = Fill(new RadialGradientPaint(c0, r0, c1, r1, stops, spread), 48, 48);
            for (int i = 0; i < actual.Length; i += 7)
            {
                double x = (i % 48) + 0.5,
                    y = (i / 48) + 0.5;
                double? found = LastCircle(x, y);
                Vector4 expected = found is { } t
                    ? new Vector4(1 - (float)Math.Clamp(t, 0, 1), 0, (float)Math.Clamp(t, 0, 1), 1)
                    : default;
                Assert.True(
                    (expected - actual[i]).Length() < 0.01f,
                    $"({x}, {y}) of the circles {c0} {r0}, {c1} {r1}: expected {expected}, found {actual[i]}"
                );
            }

            double? LastCircle(double x, double y)
            {
                const int Steps = 20_000;
                double? found = null;
                double before = Distance(first);
                for (int i = 1; i <= Steps; i++)
                {
                    double t = first + ((last - first) * i / Steps);
                    double now = Distance(t);
                    if (before * now <= 0 && r0 + (t * (r1 - r0)) >= 0)
                        found = t - ((last - first) / Steps * now / (now - before));
                    before = now;
                }

                return found;

                double Distance(double t) =>
                    Math.Sqrt(Math.Pow(x - c0.X - (t * (c1.X - c0.X)), 2) + Math.Pow(y - c0.Y - (t * (c1.Y - c0.Y)), 2))
                    - (r0 + (t * (r1 - r0)));
            }
        }
    }

    private static (PointD, double, PointD, double)[] Circles =>
        [
            (new(12, 24), 4, new(34, 22), 9),
            (new(12, 15), 7, new(34, 27), 7),
            (new(20, 21), 5, new(24, 24), 17),
            (new(24, 24), 18, new(21, 22), 3),
        ];

    [Fact]
    public void Two_equal_circles_split_the_plane()
    {
        GradientStop[] stops = [new(0, new Vector4(1, 0, 0, 1)), new(1, new Vector4(0, 0, 1, 1))];

        Vector4[] pad = Fill(new RadialGradientPaint(new(8, 8), 4, new(8, 8), 4, stops), 16, 16);

        Assert.Equal(new Vector4(1, 0, 0, 1), pad[(8 * 16) + 8]);
        Assert.Equal(new Vector4(0, 0, 1, 1), pad[0]);
        Assert.All(
            Fill(new RadialGradientPaint(new(8, 8), 4, new(8, 8), 4, stops, GradientSpread.Repeat), 16, 16),
            color => Assert.Equal(Vector4.Zero, color)
        );
    }

    [Fact]
    public void A_line_that_is_a_point_is_the_last_colour()
    {
        GradientStop[] stops = [new(0, new Vector4(1, 0, 0, 1)), new(1, new Vector4(0, 0, 1, 0.5f))];

        Assert.All(
            Fill(new LinearGradientPaint(new(8, 8), new(8, 8), stops), 16, 16),
            color => Assert.Equal(new Vector4(0, 0, 0.5f, 0.5f), color)
        );
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(3)]
    public void A_picture_made_smaller_is_the_average_of_its_pixels(int times)
    {
        // Stripes one pixel wide: reading single pixels would show either stripe, and never gray.
        using PixelBuffer stripes = PixelBuffer.Allocate(48, 48, PixelFormat.Gray8);
        for (int y = 0; y < 48; y++)
        {
            for (int x = 0; x < 48; x++)
                stripes.GetRow(0, y)[x] = (byte)(x % 2 * 255);
        }

        var paint = new ImagePaint(stripes, TileMode.Repeat, TileMode.Repeat);

        foreach (Vector4 color in Fill(paint.WithMatrix(Matrix3x2D.Scale(1.0 / times, 1.0 / times)), 16, 16))
        {
            Assert.InRange(color.X, 0.45f, 0.55f);
            Assert.Equal(1, color.W, 0.001f);
        }
    }

    [Fact]
    public void A_picture_of_an_odd_size_keeps_its_average()
    {
        using PixelBuffer picture = PaintScene.Picture();
        Vector4 average = default;
        foreach (Vector4 color in Fill(new ImagePaint(picture), 9, 7))
            average += color / 63;

        Vector4 smallest = Fill(
            new ImagePaint(picture, TileMode.Clamp, TileMode.Clamp).WithMatrix(Matrix3x2D.Scale(1e-3, 1e-3)),
            1,
            1
        )[0];

        Assert.True((average - smallest).Length() < 0.001f, $"expected {average}, found {smallest}");
    }

    [Fact]
    public void A_float_picture_loses_what_is_no_colour()
    {
        using PixelBuffer picture = PixelBuffer.Allocate(2, 1, PixelFormat.RgbaFloat);
        float[] values = [float.NaN, -1, 3, 1, float.PositiveInfinity, 0.5f, 0, 7];
        System.Runtime.InteropServices.MemoryMarshal.Cast<float, byte>(values).CopyTo(picture.GetRow(0, 0));

        Vector4[] colors = Fill(new ImagePaint(picture, sampling: ImageSampling.Nearest), 2, 1);

        Assert.Equal(new Vector4(0, 0, 3, 1), colors[0]);
        Assert.Equal(1, colors[1].W);
        Assert.Equal(65504, colors[1].X);
    }

    [Fact]
    public void Before_a_start_with_several_stops_lies_the_first_of_them()
    {
        GradientStop[] stops = [new(0, new Vector4(1, 0, 0, 1)), new(0, new Vector4(0, 0, 1, 1))];
        var paint = new LinearGradientPaint(new PointD(2, 0), new PointD(3, 0), stops);
        var pixels = new Vector4[4];

        paint.Fill(Matrix3x2D.Identity, 0, 0, pixels);

        Assert.Equal(
            [new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(0, 0, 1, 1), new Vector4(0, 0, 1, 1)],
            pixels
        );
    }

    [Fact]
    public void A_matrix_without_an_inverse_paints_nothing()
    {
        Paint paint = new SolidPaint(new ColorRgba(255, 0, 0, 255));

        Assert.All(Fill(paint.WithMatrix(new Matrix3x2D(1, 2, 2, 4, 0, 0)), 4, 4), color => Assert.Equal(Vector4.Zero, color));
        Assert.All(
            Fill(paint.WithMatrix(Matrix3x2D.Scale(1e-9, 1e-9)), 4, 4),
            color => Assert.Equal(new Vector4(1, 0, 0, 1), color)
        );
    }

    [Fact]
    public void What_is_no_gradient_is_refused()
    {
        GradientStop stop = new(0, Vector4.One);
        Assert.Throws<ArgumentException>(() => new LinearGradientPaint(new(0, 0), new(1, 1), []));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LinearGradientPaint(new(double.NaN, 0), new(1, 1), [stop]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RadialGradientPaint(new(0, 0), -1, [stop]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ConicGradientPaint(new(0, 0), [stop], 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ConicGradientPaint(new(0, 0), [stop], spread: (GradientSpread)9));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SolidPaint(new Vector4(0, 0, 0, 1.5f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SolidPaint(new Vector4(0, float.NaN, 0, 1)));
    }

    private static Vector4[] Fill(Paint paint, int width, int height)
    {
        var pixels = new Vector4[width * height];
        for (int y = 0; y < height; y++)
            paint.Fill(Matrix3x2D.Identity, 0, y, pixels.AsSpan(y * width, width));
        return pixels;
    }
}
