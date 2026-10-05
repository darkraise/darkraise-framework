using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class SnapSolverTests
{
    private static readonly SizeI Canvas = new(1000, 800);

    [Fact]
    public void Snap_NearestGuideWins_OverFartherCandidate()
    {
        var guides = ImmutableArray.Create(
            new Guide(new GuideId(1), GuideOrientation.Vertical, 90),
            new Guide(new GuideId(2), GuideOrientation.Vertical, 104)
        );

        var result = SnapSolver.Snap(new PointD(100, 400), 10, Canvas, guides, 0, SnapTargets.All);

        Assert.True(result.SnappedX);
        Assert.Equal(104, result.Point.X);
    }

    [Fact]
    public void Snap_AtExactTolerance_Snaps()
    {
        var guides = ImmutableArray.Create(
            new Guide(new GuideId(1), GuideOrientation.Vertical, 110)
        );

        var result = SnapSolver.Snap(new PointD(100, 400), 10, Canvas, guides, 0, SnapTargets.All);

        Assert.True(result.SnappedX);
        Assert.Equal(110, result.Point.X);
    }

    [Fact]
    public void Snap_JustBeyondTolerance_DoesNotSnap()
    {
        var guides = ImmutableArray.Create(
            new Guide(new GuideId(1), GuideOrientation.Vertical, 110.0001)
        );

        var result = SnapSolver.Snap(new PointD(100, 400), 10, Canvas, guides, 0, SnapTargets.All);

        Assert.False(result.SnappedX);
        Assert.Equal(100, result.Point.X);
    }

    [Fact]
    public void Snap_AxesAreIndependent_XSnapsWithoutY()
    {
        var guides = ImmutableArray.Create(
            new Guide(new GuideId(1), GuideOrientation.Vertical, 100)
        );

        var result = SnapSolver.Snap(new PointD(95, 400), 10, Canvas, guides, 0, SnapTargets.All);

        Assert.True(result.SnappedX);
        Assert.False(result.SnappedY);
        Assert.Equal(100, result.Point.X);
        Assert.Equal(400, result.Point.Y);
    }

    [Fact]
    public void Snap_HorizontalGuide_ConstrainsYNotX()
    {
        var guides = ImmutableArray.Create(
            new Guide(new GuideId(1), GuideOrientation.Horizontal, 405)
        );

        var result = SnapSolver.Snap(new PointD(100, 400), 10, Canvas, guides, 0, SnapTargets.All);

        Assert.False(result.SnappedX);
        Assert.True(result.SnappedY);
        Assert.Equal(100, result.Point.X);
        Assert.Equal(405, result.Point.Y);
    }

    [Fact]
    public void Snap_VerticalGuide_ConstrainsXNotY()
    {
        var guides = ImmutableArray.Create(
            new Guide(new GuideId(1), GuideOrientation.Vertical, 105)
        );

        var result = SnapSolver.Snap(new PointD(100, 400), 10, Canvas, guides, 0, SnapTargets.All);

        Assert.True(result.SnappedX);
        Assert.False(result.SnappedY);
        Assert.Equal(105, result.Point.X);
        Assert.Equal(400, result.Point.Y);
    }

    [Fact]
    public void Snap_Grid_SnapsToNearestMultipleOnBothAxes()
    {
        var result = SnapSolver.Snap(
            new PointD(97, 203),
            10,
            Canvas,
            ImmutableArray<Guide>.Empty,
            50,
            SnapTargets.All
        );

        Assert.True(result.SnappedX);
        Assert.True(result.SnappedY);
        Assert.Equal(100, result.Point.X);
        Assert.Equal(200, result.Point.Y);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Snap_NonPositiveGridSpacing_DisablesGridSnapping(int gridSpacing)
    {
        var result = SnapSolver.Snap(
            new PointD(97, 203),
            10,
            Canvas,
            ImmutableArray<Guide>.Empty,
            gridSpacing,
            SnapTargets.All
        );

        Assert.False(result.SnappedX);
        Assert.False(result.SnappedY);
    }

    [Fact]
    public void Snap_CanvasEdges_SnapsToAllFourEdges()
    {
        var topLeft = SnapSolver.Snap(
            new PointD(3, 4),
            10,
            Canvas,
            ImmutableArray<Guide>.Empty,
            0,
            SnapTargets.All
        );
        Assert.Equal(0, topLeft.Point.X);
        Assert.Equal(0, topLeft.Point.Y);
        Assert.True(topLeft.SnappedX);
        Assert.True(topLeft.SnappedY);

        var bottomRight = SnapSolver.Snap(
            new PointD(996, 795),
            10,
            Canvas,
            ImmutableArray<Guide>.Empty,
            0,
            SnapTargets.All
        );
        Assert.Equal(1000, bottomRight.Point.X);
        Assert.Equal(800, bottomRight.Point.Y);
        Assert.True(bottomRight.SnappedX);
        Assert.True(bottomRight.SnappedY);
    }

    [Fact]
    public void Snap_TargetsGateCanvasEdges_DisablingEdgesSuppressesEdgeSnap()
    {
        var result = SnapSolver.Snap(
            new PointD(3, 4),
            10,
            Canvas,
            ImmutableArray<Guide>.Empty,
            0,
            new SnapTargets(Guides: true, Grid: true, CanvasEdges: false)
        );

        Assert.False(result.SnappedX);
        Assert.False(result.SnappedY);
        Assert.Equal(3, result.Point.X);
        Assert.Equal(4, result.Point.Y);
    }

    [Fact]
    public void Snap_TargetsNone_ReturnsInputUnchanged()
    {
        var guides = ImmutableArray.Create(
            new Guide(new GuideId(1), GuideOrientation.Vertical, 100),
            new Guide(new GuideId(2), GuideOrientation.Horizontal, 400)
        );

        var point = new PointD(97, 403);
        var result = SnapSolver.Snap(point, 10, Canvas, guides, 50, SnapTargets.None);

        Assert.Equal(point, result.Point);
        Assert.False(result.SnappedX);
        Assert.False(result.SnappedY);
    }

    [Fact]
    public void Snap_TargetsGateGuides_DisablingGuidesLeavesGridActive()
    {
        // Guide at 98 is nearer than the grid multiple at 100; disabling Guides must
        // exclude it so the grid candidate wins instead of silently disabling snapping.
        var guides = ImmutableArray.Create(
            new Guide(new GuideId(1), GuideOrientation.Vertical, 98)
        );

        var targets = new SnapTargets(Guides: false, Grid: true, CanvasEdges: false);
        var result = SnapSolver.Snap(new PointD(97, 400), 10, Canvas, guides, 50, targets);

        Assert.True(result.SnappedX);
        Assert.Equal(100, result.Point.X);
    }

    [Fact]
    public void Snap_EmptyGuidesAndZeroCanvas_DoesNotThrow()
    {
        var result = SnapSolver.Snap(
            new PointD(5, 5),
            10,
            new SizeI(0, 0),
            ImmutableArray<Guide>.Empty,
            0,
            SnapTargets.All
        );

        Assert.True(result.SnappedX);
        Assert.True(result.SnappedY);
        Assert.Equal(0, result.Point.X);
        Assert.Equal(0, result.Point.Y);
    }
}
