using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class SliceDragTests
{
    private static Slice S(uint id, string name, int x, int y, int w, int h) => new(new SliceId(id), name, new RectI(x, y, w, h));

    [Theory]
    [InlineData(10.2, 20.7, 14.9, 22.1, 10, 20, 5, 3)]
    [InlineData(14.9, 22.1, 10.2, 20.7, 10, 20, 5, 3)]
    [InlineData(5.5, 5.5, 5.9, 5.1, 5, 5, 1, 1)]
    public void ADrawCoversTheTwoEndPixels(double ax, double ay, double cx, double cy, int x, int y, int w, int h) =>
        Assert.Equal(new RectI(x, y, w, h), SliceDrag.Draw(new PointD(ax, ay), new PointD(cx, cy), new SizeI(100, 100)));

    [Fact]
    public void ADrawIsClippedToTheCanvas()
    {
        Assert.Equal(new RectI(0, 0, 4, 4), SliceDrag.Draw(new PointD(-5, -5), new PointD(3, 3), new SizeI(100, 100)));
        Assert.True(SliceDrag.Draw(new PointD(-20, -20), new PointD(-10, -10), new SizeI(100, 100)).IsEmpty);
    }

    [Fact]
    public void AMoveShiftsTheWholeRectangle() =>
        Assert.Equal(new RectI(25, 18, 20, 20), SliceDrag.Move(new RectI(10, 10, 20, 20), 15, 8));

    [Theory]
    [InlineData(TransformHandleId.BottomRight, 5, 3, 10, 10, 25, 23)]
    [InlineData(TransformHandleId.TopLeft, 3, 4, 13, 14, 17, 16)]
    [InlineData(TransformHandleId.Top, 0, -4, 10, 6, 20, 24)]
    [InlineData(TransformHandleId.Left, 2, 0, 12, 10, 18, 20)]
    [InlineData(TransformHandleId.Right, -5, 0, 10, 10, 15, 20)]
    [InlineData(TransformHandleId.Bottom, 0, 7, 10, 10, 20, 27)]
    [InlineData(TransformHandleId.Right, -30, 0, 10, 10, 1, 20)]
    [InlineData(TransformHandleId.Left, 30, 0, 29, 10, 1, 20)]
    [InlineData(TransformHandleId.Top, 0, 30, 10, 29, 20, 1)]
    [InlineData(TransformHandleId.Bottom, 0, -30, 10, 10, 20, 1)]
    [InlineData(TransformHandleId.Rotate, 9, 9, 10, 10, 20, 20)]
    public void AHandleDragMovesItsEdgesByWholePixelsAndNeverInverts(
        TransformHandleId handle,
        int dx,
        int dy,
        int x,
        int y,
        int w,
        int h
    ) => Assert.Equal(new RectI(x, y, w, h), SliceDrag.Resize(new RectI(10, 10, 20, 20), handle, dx, dy));

    [Theory]
    [InlineData(30.4, 29.8, TransformHandleId.BottomRight)]
    [InlineData(10.0, 10.5, TransformHandleId.TopLeft)]
    [InlineData(20.2, 10.0, TransformHandleId.Top)]
    [InlineData(10.1, 20.0, TransformHandleId.Left)]
    [InlineData(20.0, 20.0, TransformHandleId.None)]
    [InlineData(50.0, 50.0, TransformHandleId.None)]
    public void AHandleIsGrabbedWithinTheTolerance(double x, double y, TransformHandleId expected) =>
        Assert.Equal(expected, SliceDrag.HitHandle(new RectI(10, 10, 20, 20), new PointD(x, y), toleranceDoc: 1.0));

    [Fact]
    public void ATinySliceKeepsAnInsideThatIsNotAHandle() =>
        Assert.Equal(TransformHandleId.None, SliceDrag.HitHandle(new RectI(0, 0, 4, 4), new PointD(2, 2), toleranceDoc: 6.0));

    [Fact]
    public void TheTopmostSliceUnderAPointIsTheLastOneInTheList()
    {
        ImmutableArray<Slice> slices = [S(1, "under", 0, 0, 50, 50), S(2, "over", 25, 25, 50, 50)];

        Assert.Equal(new SliceId(2), SliceDrag.SliceAt(slices, new PointD(30.9, 30.2))!.Id);
        Assert.Equal(new SliceId(1), SliceDrag.SliceAt(slices, new PointD(10, 10))!.Id);
        Assert.Null(SliceDrag.SliceAt(slices, new PointD(80, 80)));
        Assert.Null(SliceDrag.SliceAt(slices, new PointD(50, 10)));
    }
}
