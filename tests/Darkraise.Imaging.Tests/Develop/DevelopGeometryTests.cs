using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopGeometryTests
{
    private static readonly SizeI Source = new(400, 300);
    private static readonly PointD Centre = new(200, 150);

    private static Matrix3x2D Degrees(double degrees, PointD pivot) =>
        Matrix3x2D.Rotation(degrees * Math.PI / 180.0, pivot);

    private static void AssertSameMap(Matrix3x2D expected, Matrix3x2D actual)
    {
        Assert.Equal(expected.M11, actual.M11, 9);
        Assert.Equal(expected.M12, actual.M12, 9);
        Assert.Equal(expected.M21, actual.M21, 9);
        Assert.Equal(expected.M22, actual.M22, 9);
        Assert.Equal(expected.Tx, actual.Tx, 6);
        Assert.Equal(expected.Ty, actual.Ty, 6);
    }

    [Fact]
    public void Identity_MapsTheSourceOntoItself()
    {
        var p = DevelopGeometry.Identity.ToDocument(Source).Transform(new PointD(10, 20));
        Assert.Equal(new PointD(10, 20), p);
        Assert.True(DevelopGeometry.Identity.IsIdentity);
    }

    [Theory]
    [InlineData(1, 0, 0, 400, 300)]
    [InlineData(2, 400, 0, 400, 300)]
    [InlineData(3, 400, 300, 400, 300)]
    [InlineData(4, 0, 300, 400, 300)]
    [InlineData(5, 0, 0, 300, 400)]
    [InlineData(6, 300, 0, 300, 400)]
    [InlineData(7, 300, 400, 300, 400)]
    [InlineData(8, 0, 400, 300, 400)]
    public void EachOrientation_PutsTheSourceOriginWhereExifSays(
        int orientation,
        double x,
        double y,
        int width,
        int height
    )
    {
        var o = (DevelopOrientation)orientation;
        var g = new DevelopGeometry(o, 0, new PointD(0, 0));
        Assert.Equal(new PointD(x, y), g.ToDocument(Source).Transform(new PointD(0, 0)));
        Assert.Equal(new SizeI(width, height), DevelopGeometry.OrientedSize(o, Source));
        Assert.Equal(new RectI(0, 0, width, height), g.BaseBounds(Source));
    }

    [Fact]
    public void AnOrthogonalCanvasRotation_ComposesIntoTheOrientation()
    {
        var cw90 = new Matrix3x2D(0, -1, 1, 0, 300, 0);
        var g = DevelopGeometry.Identity.Then(cw90, Source);
        Assert.Equal(new DevelopGeometry(DevelopOrientation.Rotate90, 0, new PointD(0, 0)), g);
    }

    [Fact]
    public void AMapFollowedByItsInverse_IsExactlyIdentity()
    {
        var d = Matrix3x2D.Translation(-37, 12) * Degrees(90, Centre);
        var g = DevelopGeometry.Identity.Then(d, Source).Then(d.Invert(), Source);
        Assert.Equal(DevelopGeometry.Identity, g);
        Assert.True(g.IsIdentity);
    }

    [Fact]
    public void AnAngleBeyond45_FoldsAQuarterTurnIntoTheOrientation()
    {
        var d = Degrees(60, Centre);
        var g = DevelopGeometry.Identity.Then(d, Source);
        Assert.Equal(DevelopOrientation.Rotate90, g.Orientation);
        Assert.Equal(-30, g.AngleDegrees, 9);
        AssertSameMap(d, g.ToDocument(Source));
    }

    [Fact]
    public void Minus45_IsHeldAsPlus45()
    {
        var g = DevelopGeometry.Identity.Then(Degrees(-45, Centre), Source);
        Assert.Equal(45, g.AngleDegrees, 9);
        AssertSameMap(Degrees(-45, Centre), g.ToDocument(Source));
    }

    [Fact]
    public void AMirror_ReversesTheAngle()
    {
        var tilted = DevelopGeometry.Identity.Then(Degrees(10, Centre), Source);
        var flipH = new Matrix3x2D(-1, 0, 0, 1, 400, 0);
        var g = tilted.Then(flipH, Source);
        Assert.Equal(DevelopOrientation.MirrorHorizontal, g.Orientation);
        Assert.Equal(-10, g.AngleDegrees, 9);
        AssertSameMap(flipH * tilted.ToDocument(Source), g.ToDocument(Source));
    }

    public static TheoryData<int, int> Compositions =>
        new()
        {
            { 0, 0 },
            { 0, 1 },
            { 1, 2 },
            { 2, 3 },
            { 3, 4 },
            { 4, 5 },
            { 5, 0 },
            { 2, 5 },
        };

    private static Matrix3x2D MapFor(int key) =>
        key switch
        {
            0 => Matrix3x2D.Translation(-50, 25.5),
            1 => new Matrix3x2D(0, -1, 1, 0, 300, 0),
            2 => Degrees(7.5, new PointD(120, 80)),
            3 => new Matrix3x2D(1, 0, 0, -1, 0, 300),
            4 => Matrix3x2D.Translation(3, -4) * Degrees(-100, Centre),
            _ => new Matrix3x2D(0, 1, 1, 0, 0, 0),
        };

    [Theory]
    [MemberData(nameof(Compositions))]
    public void Then_IsTheComposedMap(int first, int second)
    {
        var a = DevelopGeometry.Identity.Then(MapFor(first), Source);
        var b = a.Then(MapFor(second), Source);
        AssertSameMap(MapFor(second) * MapFor(first), b.ToDocument(Source));
        Assert.InRange(b.AngleDegrees, -45 + 1e-9, 45);
    }

    [Fact]
    public void FromMatrix_SnapsANoiseAngleToExactlyZero()
    {
        var g = DevelopGeometry.FromMatrix(Matrix3x2D.Rotation(1e-8 * Math.PI / 180.0), Source);
        Assert.Equal(0, g.AngleDegrees);
    }

    [Fact]
    public void FromMatrix_RefusesAScale()
    {
        Assert.Throws<ArgumentException>(() =>
            DevelopGeometry.FromMatrix(Matrix3x2D.Scale(2, 2), Source)
        );
    }

    [Theory]
    [InlineData(4, 8, 0, true)]
    [InlineData(4, 8, 2, true)]
    [InlineData(4, 8, 3, false)]
    [InlineData(4.5, 8, 0, false)]
    public void IsExactAt_RequiresAWholeOffsetAtTheLevel(double x, double y, int level, bool exact)
    {
        var g = new DevelopGeometry(DevelopOrientation.Normal, 0, new PointD(x, y));
        Assert.Equal(exact, g.IsExactAt(Source, level));
    }

    [Fact]
    public void AnOrientationOverAnOddSide_IsNotExactAtLevelOne()
    {
        var g = new DevelopGeometry(DevelopOrientation.Rotate90, 0, new PointD(0, 0));
        Assert.True(g.IsExactAt(new SizeI(400, 300), 1));
        Assert.False(g.IsExactAt(new SizeI(400, 301), 1));
    }

    [Fact]
    public void AnAngle_IsNeverExact_AndWidensTheBounds()
    {
        var g = new DevelopGeometry(DevelopOrientation.Normal, 5, new PointD(0, 0));
        Assert.False(g.IsExactAt(Source, 0));
        var bounds = g.BaseBounds(Source);
        Assert.True(bounds.Width > 400 && bounds.Height > 300);
    }

    [Fact]
    public void ToDocumentAtLevel_DividesOnlyTheTranslation()
    {
        var g = new DevelopGeometry(DevelopOrientation.Rotate90, 0, new PointD(8, 4));
        var full = g.ToDocument(Source);
        var level2 = g.ToDocumentAtLevel(Source, 2);
        Assert.Equal(full with { Tx = full.Tx / 4, Ty = full.Ty / 4 }, level2);
    }
}
