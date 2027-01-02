using Darkraise.Graphics;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Tests.Graphics;

public sealed class PathBuilderTests
{
    [Fact]
    public void A_segment_after_a_close_starts_at_the_closed_contours_start()
    {
        GraphicsPath path = new PathBuilder().MoveTo(1, 2).LineTo(5, 2).LineTo(5, 6).Close().LineTo(9, 9).ToPath();

        Assert.Equal(
            [PathVerb.Move, PathVerb.Line, PathVerb.Line, PathVerb.Close, PathVerb.Move, PathVerb.Line],
            path.Verbs.ToArray()
        );
        Assert.Equal(new PointD(1, 2), path.Points[3]);
    }

    [Fact]
    public void A_contour_with_no_segment_is_dropped()
    {
        GraphicsPath path = new PathBuilder().MoveTo(1, 1).MoveTo(2, 2).LineTo(3, 3).MoveTo(4, 4).ToPath();

        Assert.Equal([new PointD(2, 2), new PointD(3, 3)], path.Points.ToArray());
        Assert.True(new PathBuilder().MoveTo(1, 1).ToPath().IsEmpty);
    }

    [Fact]
    public void A_segment_before_the_first_contour_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => new PathBuilder().LineTo(1, 1));
        Assert.Throws<InvalidOperationException>(() => new PathBuilder().ArcTo(1, 1, 0, false, true, 4, 4));
    }

    // (-4, 3) and (4, 3) lie on the circles of radius 5 around (0, 0) and (0, 6). With y down, clockwise runs over the top.
    [Theory]
    [InlineData(false, true, 1)]
    [InlineData(false, false, 5)]
    [InlineData(true, true, -5)]
    [InlineData(true, false, 11)]
    public void An_arc_takes_the_side_its_flags_name(bool large, bool clockwise, double middle)
    {
        GraphicsPath path = new PathBuilder().MoveTo(-4, 3).ArcTo(5, 5, 0, large, clockwise, 4, 3).ToPath();

        Assert.Equal(middle, Middle(path).Y, 0.01);
        Assert.Equal(new PointD(4, 3), path.Points[^1]);
    }

    [Fact]
    public void An_arc_whose_radii_are_too_small_is_scaled_up()
    {
        GraphicsPath path = new PathBuilder().MoveTo(0, 0).ArcTo(1, 1, 0, false, true, 10, 0).ToPath();

        Assert.Equal(-5, Middle(path).Y, 0.01);
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(5, double.NaN)]
    public void An_arc_without_an_ellipse_is_a_line(double radiusX, double radiusY)
    {
        GraphicsPath path = new PathBuilder().MoveTo(0, 0).ArcTo(radiusX, radiusY, 0, false, true, 10, 0).ToPath();

        Assert.Equal([PathVerb.Move, PathVerb.Line], path.Verbs.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_arc_of_a_huge_ellipse_keeps_its_length(bool clockwise)
    {
        for (double radius = 1e5; radius < 1e40; radius *= 3.7)
        {
            RectD small = Arc(false).GetControlBounds(),
                large = Arc(true).GetControlBounds();

            Assert.InRange(small.Width, 100, 101);
            Assert.InRange(small.Height, 70, 71);
            Assert.InRange(large.Width / radius, 1.99, 2.4);

            GraphicsPath Arc(bool isLarge) =>
                new PathBuilder().MoveTo(0, 0).ArcTo(radius, radius, 0, isLarge, clockwise, 100, 70).ToPath();
        }
    }

    [Fact]
    public void An_ellipse_stays_on_its_equation()
    {
        GraphicsPath path = GraphicsPath.Ellipse(new RectD(10, 20, 80, 40));

        foreach (PointD point in OnCurve(path))
            Assert.Equal(1, Math.Pow((point.X - 50) / 40, 2) + Math.Pow((point.Y - 40) / 20, 2), 0.001);
        Assert.Equal(new RectD(10, 20, 80, 40), path.GetControlBounds());
    }

    [Fact]
    public void A_full_turn_of_an_arc_ends_where_it_starts()
    {
        GraphicsPath path = new PathBuilder().AddArc(new PointD(5, 5), 3, 3, 1, 99).ToPath();

        Assert.Equal(path.Points[0].X, path.Points[^1].X, 1e-12);
        Assert.Equal(path.Points[0].Y, path.Points[^1].Y, 1e-12);
        Assert.Equal(4, path.Verbs.ToArray().Count(verb => verb == PathVerb.Cubic));
    }

    [Fact]
    public void Corners_wider_than_the_rectangle_make_an_ellipse()
    {
        GraphicsPath path = new PathBuilder().AddRoundedRectangle(new RectD(0, 0, 10, 6), 99, 99).ToPath();

        Assert.Equal(GraphicsPath.Ellipse(new RectD(0, 0, 10, 6)).Points.ToArray(), path.Points.ToArray());
    }

    [Fact]
    public void Adding_a_path_moves_it()
    {
        GraphicsPath source = new PathBuilder().MoveTo(0, 0).QuadraticTo(1, 1, 2, 0).CubicTo(3, 3, 4, 4, 5, 0).Close().ToPath();

        GraphicsPath added = new PathBuilder().AddPath(source, Matrix3x2D.Translation(10, 20)).ToPath();

        Assert.Equal(source.Verbs.ToArray(), added.Verbs.ToArray());
        Assert.Equal(source.Transform(Matrix3x2D.Translation(10, 20)).Points.ToArray(), added.Points.ToArray());
    }

    private static PointD Middle(GraphicsPath path)
    {
        PointD[] points = [.. OnCurve(path)];
        return points.MinBy(point => Math.Abs(point.X - ((path.Points[0].X + path.Points[^1].X) / 2)));
    }

    private static IEnumerable<PointD> OnCurve(GraphicsPath path)
    {
        PointD[] points = path.Points.ToArray();
        PointD from = points[0];
        int next = 1;
        foreach (PathVerb verb in path.Verbs.ToArray())
        {
            if (verb != PathVerb.Cubic)
                continue;
            (PointD a, PointD b, PointD to) = (points[next], points[next + 1], points[next + 2]);
            next += 3;
            for (int i = 0; i <= 200; i++)
            {
                double t = i / 200.0,
                    u = 1 - t;
                yield return new PointD(
                    (u * u * u * from.X) + (3 * u * u * t * a.X) + (3 * u * t * t * b.X) + (t * t * t * to.X),
                    (u * u * u * from.Y) + (3 * u * u * t * a.Y) + (3 * u * t * t * b.Y) + (t * t * t * to.Y)
                );
            }

            from = to;
        }
    }
}
