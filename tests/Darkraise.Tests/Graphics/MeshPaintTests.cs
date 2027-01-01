using System.Diagnostics;
using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Tests.Graphics;

public sealed class MeshPaintTests
{
    private static readonly Vector4 Red = new(1, 0, 0, 1);
    private static readonly Vector4 Green = new(0, 1, 0, 1);
    private static readonly Vector4 Blue = new(0, 0, 1, 1);
    private static readonly Vector4 White = Vector4.One;

    [Fact]
    public void A_triangle_mixes_its_corners_by_their_share()
    {
        PointD a = new(3, 2),
            b = new(28, 9),
            c = new(8, 29);
        var paint = new MeshPaint([new(a, Red), new(b, Green), new(c, Blue)], [0, 1, 2]);

        Vector4[] actual = Fill(paint, Matrix3x2D.Identity, 32);

        double area = Cross(a, b, c);
        for (int i = 0; i < actual.Length; i++)
        {
            var p = new PointD((i % 32) + 0.5, (i / 32) + 0.5);
            double u = Cross(b, c, p) / area,
                v = Cross(c, a, p) / area,
                w = Cross(a, b, p) / area;
            Vector4 expected = u >= 0 && v >= 0 && w >= 0 ? new Vector4((float)u, (float)v, (float)w, 1) : Vector4.Zero;
            Assert.True((expected - actual[i]).Length() < 1e-5f, $"{p}: expected {expected}, found {actual[i]}");
        }
    }

    [Theory]
    [InlineData(1.0, 0.0)]
    [InlineData(0.8, 0.6)]
    [InlineData(0.31, -0.2)]
    public void Triangles_side_by_side_leave_no_pixel_out(double cos, double sin)
    {
        var vertices = new MeshVertex[21 * 21];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new MeshVertex(
                new PointD((i % 21 * 10) - 100, (i / 21 * 10) - 100),
                new Vector4(0.25f, 0.5f, 0.75f, 1)
            );

        Vector4[] actual = Fill(MeshPaint.FromLattice(vertices, 21), new Matrix3x2D(cos, -sin, sin, cos, -20, -10), 64);

        Assert.All(actual, color => Assert.True((color - new Vector4(0.25f, 0.5f, 0.75f, 1)).Length() < 1e-5f));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Triangles_over_each_other_are_limited(bool isMoved)
    {
        Paint paint = CreatePile(100);
        if (isMoved)
            paint = paint.WithMatrix(Matrix3x2D.Translation(-1, -1));
        using PixelBuffer pixels = PixelBuffer.Allocate(64, 64, PixelFormat.Rgba8);

        // Each covers all 4096 pixels, and takes 16 for each of the 64 rows.
        new Canvas(pixels, default, new GraphicsLimits { MaxMeshPixels = 512_000 }).FillClip(paint);
        var canvas = new Canvas(pixels, default, new GraphicsLimits { MaxMeshPixels = 511_999 });
        Assert.Throws<ImageLimitExceededException>(() => canvas.FillClip(paint));

        // What is outside the clip costs nothing.
        canvas.Clip(GraphicsPath.Rectangle(new RectD(0, 0, 32, 64)));
        canvas.FillClip(paint);
    }

    [Fact]
    public void Small_triangles_cost_what_they_cover()
    {
        MeshVertex[] vertices = [.. Enumerable.Range(0, 65 * 65).Select(i => new MeshVertex(new PointD(i % 65, i / 65), Red))];
        var paint = MeshPaint.FromLattice(vertices, 65);

        Assert.Equal((64 * 64) + (64 * 64 * 2 * 16), paint.CountWork(Matrix3x2D.Identity, new RectI(0, 0, 64, 64)));
        Assert.Equal(0, paint.CountWork(Matrix3x2D.Identity, new RectI(100, 0, 64, 64)));
    }

    [Fact]
    public void The_cost_of_a_small_area_does_not_take_a_look_at_the_whole_mesh()
    {
        const int Side = 1_001;
        var vertices = new MeshVertex[Side * Side];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new MeshVertex(new PointD(i % Side, i / Side), Red);
        var paint = MeshPaint.FromLattice(vertices, Side);
        var clock = Stopwatch.StartNew();

        long[] costs =
        [
            .. Enumerable
                .Range(0, 10_000)
                .Select(i => paint.CountWork(Matrix3x2D.Identity, new RectI(i % 900, 1 + (i % 990), 4, 4))),
        ];

        // Reading all two million triangles for each area takes more than a minute, and those in its rows about a second.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"{clock.Elapsed}");
        Assert.Equal(costs[1], costs[902]);
        Assert.True(costs[1] >= (4 * 4) + (4 * 4 * 2 * 16), $"{costs[1]}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_row_of_many_triangles_can_be_stopped(bool isMoved)
    {
        Paint paint = CreatePile(3);
        if (isMoved)
            paint = paint.WithMatrix(Matrix3x2D.Translation(-1, -1));

        Assert.Throws<OperationCanceledException>(() =>
            paint.Fill(Matrix3x2D.Identity, 0, 0, new Vector4[8], new CancellationToken(true))
        );
    }

    private static MeshPaint CreatePile(int triangles) =>
        new(
            [new(new PointD(-9, -9), Red), new(new PointD(999, -9), Green), new(new PointD(-9, 999), Blue)],
            [.. Enumerable.Repeat((int[])[0, 1, 2], triangles).SelectMany(corners => corners)]
        );

    [Fact]
    public void The_later_triangle_shows()
    {
        MeshVertex[] vertices =
        [
            new(new(0, 0), Red),
            new(new(40, 0), Red),
            new(new(0, 40), Red),
            new(new(0, 0), Blue),
            new(new(40, 0), Blue),
            new(new(0, 40), Blue),
        ];

        Assert.Equal(Blue, Fill(new MeshPaint(vertices, [0, 1, 2, 3, 4, 5]), Matrix3x2D.Identity, 8)[9]);
        Assert.Equal(Red, Fill(new MeshPaint(vertices, [3, 4, 5, 0, 1, 2]), Matrix3x2D.Identity, 8)[9]);
    }

    [Fact]
    public void A_straight_patch_mixes_its_corners()
    {
        // Twelve points around a square of side 60, a third of a side apart, going down first as PDF's u is across.
        PointD[] edge =
        [
            new(2, 2),
            new(2, 22),
            new(2, 42),
            new(2, 62),
            new(22, 62),
            new(42, 62),
            new(62, 62),
            new(62, 42),
            new(62, 22),
            new(62, 2),
            new(42, 2),
            new(22, 2),
        ];
        var patch = new MeshPatch(edge, [Red, Green, Blue, White]);
        Assert.Equal(new PointD(22, 22), patch.Points[12]);
        Assert.Equal(new PointD(22, 42), patch.Points[13]);
        Assert.Equal(new PointD(42, 42), patch.Points[14]);
        Assert.Equal(new PointD(42, 22), patch.Points[15]);

        Vector4[] actual = Fill(new MeshPaint([patch]), Matrix3x2D.Identity, 64);

        for (int i = 0; i < actual.Length; i++)
        {
            float u = ((i % 64) + 0.5f - 2) / 60,
                v = ((i / 64) + 0.5f - 2) / 60;
            Vector4 expected =
                u is >= 0 and <= 1 && v is >= 0 and <= 1
                    ? Vector4.Lerp(Vector4.Lerp(Red, Green, v), Vector4.Lerp(White, Blue, v), u)
                    : Vector4.Zero;
            Assert.True((expected - actual[i]).Length() < 0.01f, $"({i % 64}, {i / 64}): expected {expected}, found {actual[i]}");
        }
    }

    [Fact]
    public void A_bent_patch_ends_at_its_curves()
    {
        // The middle of the upper edge lies three quarters of the way to its inner points: at 30 - 0.75 * 24 = 12.
        PointD[] edge =
        [
            new(4, 30),
            new(4, 40),
            new(4, 50),
            new(4, 60),
            new(24, 60),
            new(44, 60),
            new(60, 60),
            new(60, 50),
            new(60, 40),
            new(60, 30),
            new(44, 6),
            new(20, 6),
        ];

        Vector4[] actual = Fill(new MeshPaint([new MeshPatch(edge, [Red, Red, Red, Red])]), Matrix3x2D.Identity, 64);

        Assert.Equal(Vector4.Zero, actual[(11 * 64) + 32]);
        Assert.Equal(Red, actual[(12 * 64) + 32]);
        Assert.Equal(Vector4.Zero, actual[(12 * 64) + 8]);
    }

    [Fact]
    public void What_is_no_mesh_is_refused()
    {
        MeshVertex vertex = new(new(0, 0), Red);
        Assert.Throws<ArgumentException>(() => new MeshPaint([vertex], [0, 0]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MeshPaint([vertex], [0, 0, 1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MeshPaint([new(new(double.NaN, 0), Red)], [0, 0, 0]));
        Assert.Throws<ArgumentException>(() => MeshPaint.FromLattice([vertex, vertex, vertex], 2));
        Assert.Throws<ArgumentException>(() => new MeshPatch([new(0, 0)], [Red, Red, Red, Red]));
        Assert.Throws<ImageLimitExceededException>(() => new MeshPaint([vertex], new int[3 * ((1 << 21) + 1)]));
        var huge = new MeshPatch(
            [.. Enumerable.Range(0, 12).Select(i => new PointD(i * 1e6, i % 3 * 1e6))],
            [Red, Red, Red, Red]
        );
        Assert.Throws<ImageLimitExceededException>(() =>
            Fill(new MeshPaint(Enumerable.Repeat(huge, 600)), Matrix3x2D.Identity, 1)
        );
    }

    private static double Cross(PointD a, PointD b, PointD c) => ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));

    private static Vector4[] Fill(Paint paint, Matrix3x2D matrix, int size)
    {
        var pixels = new Vector4[size * size];
        for (int y = 0; y < size; y++)
            paint.Fill(matrix, 0, y, pixels.AsSpan(y * size, size));
        return pixels;
    }
}
