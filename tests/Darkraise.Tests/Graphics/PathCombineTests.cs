using Darkraise.Graphics;
using Darkraise.Graphics.Rasterization;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Tests.Graphics;

public sealed class PathCombineTests
{
    private const int Size = 64;
    private const int Scale = 4;

    private static readonly GraphicsPath Square = GraphicsPath.Rectangle(new RectD(10, 10, 30, 30));
    private static readonly GraphicsPath Circle = GraphicsPath.Ellipse(new RectD(15, 15, 34, 34));

    private static Dictionary<string, (GraphicsPath First, GraphicsPath Second)> Pairs { get; } =
        new()
        {
            ["apart"] = (Square, GraphicsPath.Rectangle(new RectD(45, 45, 10, 10))),
            ["crossing"] = (Square, Circle),
            ["the same"] = (Circle, Circle),
            ["the same backwards"] = (Square, Polygon(10, 10, 10, 40, 40, 40, 40, 10)),
            ["inside"] = (GraphicsPath.Rectangle(new RectD(5, 5, 50, 50)), Circle),
            ["side by side"] = (Square, GraphicsPath.Rectangle(new RectD(40, 10, 15, 30))),
            ["part of a side"] = (Square, GraphicsPath.Rectangle(new RectD(40, 17, 15, 12))),
            ["a side over a side"] = (Square, GraphicsPath.Rectangle(new RectD(25, 10, 15, 40))),
            ["corner on corner"] = (Square, GraphicsPath.Rectangle(new RectD(40, 40, 15, 15))),
            ["corner on side"] = (Square, Polygon(40, 25, 55, 15, 55, 35)),
            ["circle in a square"] = (GraphicsPath.Rectangle(new RectD(15, 15, 34, 34)), Circle),
            ["circles that touch"] = (
                GraphicsPath.Ellipse(new RectD(5, 20, 25, 25)),
                GraphicsPath.Ellipse(new RectD(30, 20, 25, 25))
            ),
            ["circles that touch inside"] = (Circle, GraphicsPath.Ellipse(new RectD(15, 22, 20, 20))),
            ["circle turned a little"] = (Circle, Turned(Circle, 1e-4)),
            ["square turned a little"] = (Square, Turned(Square, 1e-7)),
            ["square moved a little"] = (Square, Square.Transform(Matrix3x2D.Translation(3e-9, -2e-9))),
            ["halves of a curve"] = (
                new PathBuilder().MoveTo(5, 50).CubicTo(15, 0, 45, 0, 55, 50).ToPath(),
                // The first half of the same curve, closed below.
                new PathBuilder()
                    .MoveTo(5, 50)
                    .CubicTo(10, 25, 20, 12.5, 30, 12.5)
                    .LineTo(30, 50)
                    .ToPath()
            ),
            ["star"] = (Polygon(32, 4, 48, 56, 6, 22, 58, 22, 16, 56), Circle),
            ["loop"] = (new PathBuilder().MoveTo(10, 54).CubicTo(80, 4, -16, 4, 54, 54).ToPath(), Square),
            ["cusp"] = (new PathBuilder().MoveTo(10, 50).CubicTo(60, 8, 4, 8, 54, 50).ToPath(), Circle),
            ["empty"] = (Square, GraphicsPath.Empty),
            ["flat"] = (Square, Polygon(5, 20, 60, 20, 30, 20)),
        };

    public static TheoryData<string> Names => [.. Pairs.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void Combining_two_shapes_combines_their_insides(string name)
    {
        foreach (FillRule rule in Enum.GetValues<FillRule>())
        {
            AssertCombines(Pairs[name].First, Pairs[name].Second, rule, name);
            AssertCombines(Pairs[name].Second, Pairs[name].First, rule, name + ", swapped");
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Combining_random_shapes_combines_their_insides(int seed)
    {
        var random = new Random(seed);
        for (int i = 0; i < 30; i++)
            AssertCombines(NextFor(random, seed), NextFor(random, seed), (FillRule)random.Next(2), $"{seed}/{i}");
    }

    // On whole numbers, so that corners and edges often meet.
    internal static GraphicsPath NextFor(Random random, int seed)
    {
        var path = new PathBuilder();
        for (int contour = random.Next(1, 3); contour > 0; contour--)
        {
            path.MoveTo(At(), At());
            for (int k = random.Next(2, 6); k > 0; k--)
            {
                _ = random.Next(4) switch
                {
                    0 => path.QuadraticTo(At(), At(), At(), At()),
                    1 => path.CubicTo(At(), At(), At(), At(), At(), At()),
                    _ => path.LineTo(At(), At()),
                };
            }
        }

        return path.ToPath();

        int At() => seed % 2 == 0 ? random.Next(2, 62) : random.Next(1, 8) * 8;
    }

    // The limit allows 131,072 steps. Told apart by boxes alone, these two would take millions.
    [Theory]
    [InlineData(1e-3)]
    [InlineData(1e-5)]
    public void Slanted_curves_side_by_side_are_soon_told_apart(double gap)
    {
        GraphicsPath first = new PathBuilder().MoveTo(0, 0).QuadraticTo(400, 600, 1000, 1000).LineTo(1000, 0).ToPath(),
            second = new PathBuilder().MoveTo(0, gap).QuadraticTo(400, 600 + gap, 1000, 1000 + gap).LineTo(0, 2000).ToPath();

        GraphicsPath shared = first.Combine(
            second,
            PathOperation.Intersection,
            limits: new GraphicsLimits { MaxPathPoints = 2_048 }
        );

        Assert.True(shared.IsEmpty);
    }

    [Fact]
    public void Curves_stay_curves()
    {
        GraphicsPath whole = Circle.Combine(GraphicsPath.Rectangle(new RectD(0, 0, 64, 64)), PathOperation.Intersection);
        GraphicsPath cut = Circle.Combine(GraphicsPath.Rectangle(new RectD(0, 0, 32, 64)), PathOperation.Intersection);

        Assert.Equal(4, Count(whole, PathVerb.Cubic));
        Assert.Equal(0, Count(whole, PathVerb.Line));
        Assert.Equal(2, Count(cut, PathVerb.Cubic));
        Assert.Equal(1, Count(cut, PathVerb.Move));
        Assert.Contains(new PointD(49, 32), whole.Points.ToArray());

        static int Count(GraphicsPath path, PathVerb verb) => path.Verbs.Count(verb);
    }

    [Fact]
    public void Shapes_far_away_and_tiny_ones_combine_too()
    {
        foreach (Matrix3x2D matrix in (Matrix3x2D[])[Matrix3x2D.Scale(1e-6, 1e-6), Matrix3x2D.Scale(1e7, 1e7)])
        {
            Matrix3x2D back = Matrix3x2D.Scale(1 / matrix.M11, 1 / matrix.M22);
            GraphicsPath actual = Square.Transform(matrix).Combine(Circle.Transform(matrix), PathOperation.Difference);
            AssertSame(Square.Combine(Circle, PathOperation.Difference), actual.Transform(back), "scaled");
        }
    }

    [Fact]
    public void A_point_that_is_nowhere_is_left_out()
    {
        GraphicsPath broken = new PathBuilder()
            .MoveTo(10, 10)
            .LineTo(40, 10)
            .LineTo(double.NaN, 3)
            .LineTo(40, 40)
            .CubicTo(1, 1, double.PositiveInfinity, 0, 3, 3)
            .LineTo(10, 40)
            .ToPath();

        AssertSame(Square, broken.Combine(GraphicsPath.Empty, PathOperation.Union), "broken");
    }

    // Tall bars beside each other: every winding looks at all of them, though few lines are crossed.
    [Fact]
    public void Looking_past_many_pieces_counts_too()
    {
        var bars = new PathBuilder();
        for (int i = 0; i < 60_000; i++)
            bars.AddRectangle(new RectD(i * 2, i % 2 * 5, 1, 4));

        Assert.Throws<ImageLimitExceededException>(() =>
            bars.ToPath()
                .Combine(GraphicsPath.Empty, PathOperation.Union, cancellationToken: TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public void Too_many_crossings_are_refused()
    {
        PathBuilder across = new(),
            down = new();
        for (int i = 0; i < 400; i++)
        {
            across.AddRectangle(new RectD(0, i * 2, 800, 1));
            down.AddRectangle(new RectD(i * 2, 0, 1, 800));
        }

        Assert.Throws<ImageLimitExceededException>(() =>
            across
                .ToPath()
                .Combine(
                    down.ToPath(),
                    PathOperation.Union,
                    limits: new GraphicsLimits { MaxPathPoints = 100_000 },
                    cancellationToken: TestContext.Current.CancellationToken
                )
        );
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            across.ToPath().Combine(down.ToPath(), PathOperation.Union, cancellationToken: stop.Token)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => Square.Combine(Circle, (PathOperation)4));
    }

    private static void AssertCombines(GraphicsPath first, GraphicsPath second, FillRule rule, string name)
    {
        byte[] a = Cover(first, rule),
            b = Cover(second, rule);
        // A curve that is cut is drawn with other lines, so a pixel beside an outline tells nothing.
        int[] plain = [.. Enumerable.Range(0, a.Length).Where(i => IsPlain(a, i) && IsPlain(b, i))];
        foreach (PathOperation operation in Enum.GetValues<PathOperation>())
        {
            GraphicsPath combined = first.Combine(second, operation, rule, rule);
            foreach (FillRule either in Enum.GetValues<FillRule>())
            {
                byte[] actual = Cover(combined, either);
                foreach (int i in plain)
                {
                    bool one = a[i] != 0,
                        two = b[i] != 0;
                    bool expected = operation switch
                    {
                        PathOperation.Union => one || two,
                        PathOperation.Intersection => one && two,
                        PathOperation.Difference => one && !two,
                        _ => one != two,
                    };
                    // A gap too thin for the inputs' own lines may show.
                    Assert.True(
                        Math.Abs(actual[i] - (expected ? 255 : 0)) <= 3,
                        $"{name}, {operation} of {rule}, filled {either}, at ({(double)(i % (Size * Scale)) / Scale:F1}, "
                            + $"{(double)(i / (Size * Scale)) / Scale:F1}): expected {expected}, found {actual[i]}"
                    );
                }
            }
        }
    }

    private static bool IsPlain(byte[] coverage, int at)
    {
        const int Row = Size * Scale;
        int x = at % Row,
            y = at / Row;
        if (coverage[at] is not (0 or 255))
            return false;
        for (int k = 0; k < 9; k++)
        {
            int column = Math.Clamp(x + (k % 3) - 1, 0, Row - 1),
                row = Math.Clamp(y + (k / 3) - 1, 0, Row - 1);
            if (coverage[(row * Row) + column] != coverage[at])
                return false;
        }

        return true;
    }

    private static void AssertSame(GraphicsPath expected, GraphicsPath actual, string name)
    {
        byte[] a = Cover(expected, FillRule.NonZero),
            b = Cover(actual, FillRule.NonZero);
        for (int i = 0; i < a.Length; i++)
            Assert.True(Math.Abs(a[i] - b[i]) <= 2, $"{name}, {i}: expected {a[i]}, found {b[i]}");
    }

    private static byte[] Cover(GraphicsPath path, FillRule rule)
    {
        var clip = new RectI(0, 0, Size * Scale, Size * Scale);
        var sink = new CoverageImage(clip);
        CoverageRasterizer.Draw(
            path,
            Matrix3x2D.Scale(Scale, Scale),
            rule,
            clip,
            GraphicsLimits.Default,
            sink,
            TestContext.Current.CancellationToken
        );
        return sink.Pixels;
    }

    private static GraphicsPath Polygon(params double[] points)
    {
        var path = new PathBuilder().MoveTo(points[0], points[1]);
        for (int i = 2; i < points.Length; i += 2)
            path.LineTo(points[i], points[i + 1]);
        return path.Close().ToPath();
    }

    private static GraphicsPath Turned(GraphicsPath path, double angle) =>
        path.Transform(Matrix3x2D.Rotation(angle, new PointD(32, 32)));
}
