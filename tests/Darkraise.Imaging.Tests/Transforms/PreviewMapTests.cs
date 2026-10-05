using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Transforms;

public sealed class PreviewMapTests
{
    private static QuadD Quad(
        double x0,
        double y0,
        double x1,
        double y1,
        double x2,
        double y2,
        double x3,
        double y3
    ) => new(new PointD(x0, y0), new PointD(x1, y1), new PointD(x2, y2), new PointD(x3, y3));

    [Fact]
    public void AnAffineMapInvertsBackToTheSourcePoint()
    {
        var forward = Matrix3x2D.Rotation(0.3, new PointD(50, 40)) * Matrix3x2D.Scale(1.5, 0.75);
        var map = PreviewMap.Affine(forward);

        var dest = forward.Transform(new PointD(17, 29));
        Assert.True(map.TryInverse(dest, out var source));

        Assert.Equal(17, source.X, 9);
        Assert.Equal(29, source.Y, 9);
        Assert.False(map.IsPerspective);
    }

    [Fact]
    public void APerspectiveMapInvertsBackToTheSourcePoint()
    {
        var from = Quad(0, 0, 100, 0, 100, 100, 0, 100);
        var to = Quad(10, 5, 90, 20, 110, 95, -5, 80);
        var forward = TransformGeometry.SolveHomography(from, to);
        var map = PreviewMap.Perspective(forward);

        Assert.True(map.TryInverse(new PointD(90, 20), out var source));

        Assert.Equal(100, source.X, 6);
        Assert.Equal(0, source.Y, 6);
        Assert.True(map.IsPerspective);
    }

    [Fact]
    public void APointOnTheHorizonHasNoInverse()
    {
        // w = x - 50 + 1 vanishes on the line x = 49 in destination space for this inverse.
        var inverse = new Homography(1, 0, 0, 0, 1, 0, 1, 0, -49);
        var map = PreviewMap.Perspective(inverse.Invert());

        Assert.False(map.TryInverse(new PointD(49, 10), out _));
    }

    [Fact]
    public void TheMappedRegionIsTheClampedBoundsOfTheMovedSource()
    {
        var map = PreviewMap.Affine(Matrix3x2D.Translation(30, -20));

        var region = map.MappedRegion(new RectD(10, 10, 50, 40), new SizeI(200, 100));

        // (40, -10) .. (90, 30), clamped at the top edge.
        Assert.Equal(new RectI(40, 0, 50, 30), region);
    }

    [Fact]
    public void AHorizonCrossingMapsToTheWholeCanvas()
    {
        var from = Quad(0, 0, 100, 0, 100, 100, 0, 100);
        // An extreme pull: the far edge nearly vanishes, which puts the horizon inside the source.
        var to = Quad(0, 0, 100, 0, 51, 1e-4, 49, 1e-4);
        var forward = TransformGeometry.SolveHomography(from, to);
        var map = PreviewMap.Perspective(forward);

        var region = map.MappedRegion(new RectD(0, -50, 200, 250), new SizeI(300, 300));

        Assert.Equal(new RectI(0, 0, 300, 300), region);
    }

    [Theory]
    [InlineData(0, 0, 100, 0, 100, 100, 0, 100, true)] // square, clockwise on screen
    [InlineData(0, 0, 0, 100, 100, 100, 100, 0, true)] // the other winding
    [InlineData(10, 5, 90, 20, 110, 95, -5, 80, true)] // a real distort
    [InlineData(0, 0, 100, 100, 100, 0, 0, 100, false)] // bow-tie: two edges cross
    [InlineData(0, 0, 100, 0, 30, 30, 0, 100, false)] // reflex corner: concave
    [InlineData(0, 0, 50, 0, 100, 0, 0, 100, false)] // three collinear corners
    public void OnlyAStrictlyConvexQuadIsAccepted(
        double x0,
        double y0,
        double x1,
        double y1,
        double x2,
        double y2,
        double x3,
        double y3,
        bool expected
    ) =>
        Assert.Equal(
            expected,
            TransformGeometry.IsConvexQuad(Quad(x0, y0, x1, y1, x2, y2, x3, y3))
        );
}
