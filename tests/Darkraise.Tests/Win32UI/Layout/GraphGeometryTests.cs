namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class GraphGeometryTests
{
    [Theory]
    [InlineData(0, 0, 10000, 0, 100, -10, 100, 20, true)]
    [InlineData(0, 0, 10000, 0, 100, 1, 100, 20, false)]
    public void LongSegmentUsesExactRectangleIntersection(
        float ax, float ay, float bx, float by,
        float rx, float ry, float rw, float rh,
        bool expected)
    {
        // Mutation caught: replacing slab clipping with sampled points skips the 20-unit obstacle.
        Assert.Equal(expected, GraphGeometry.SegmentIntersectsRect(
            new(ax, ay), new(bx, by), new(rx, ry, rw, rh)));
    }

    [Fact]
    public void TinyFarParallelSegmentsDoNotShareAnEndpoint()
    {
        Assert.Equal(
            SegmentIntersectionKind.None,
            GraphGeometry.IntersectSegments(
                new(0f, 0f), new(0f, 1e-6f),
                new(100f, 0f), new(100f, 1e-6f)));
    }

    [Fact]
    public void DegenerateAndNondegenerateSegmentsHaveExplicitContactKinds()
    {
        Assert.Equal(SegmentIntersectionKind.SharedEndpoint,
            GraphGeometry.IntersectSegments(new(2f, 3f), new(2f, 3f), new(2f, 3f), new(2f, 3f)));
        Assert.Equal(SegmentIntersectionKind.None,
            GraphGeometry.IntersectSegments(new(2f, 3f), new(2f, 3f), new(20f, 30f), new(20f, 30f)));
        Assert.Equal(SegmentIntersectionKind.SharedEndpoint,
            GraphGeometry.IntersectSegments(new(0f, 0f), new(0f, 0f), new(0f, 0f), new(10f, 0f)));
        Assert.Equal(SegmentIntersectionKind.EndpointOnInterior,
            GraphGeometry.IntersectSegments(new(5f, 0f), new(5f, 0f), new(0f, 0f), new(10f, 0f)));
        Assert.Equal(SegmentIntersectionKind.None,
            GraphGeometry.IntersectSegments(new(5f, 1f), new(5f, 1f), new(0f, 0f), new(10f, 0f)));
    }

    [Fact]
    public void SegmentClassificationRetainsEveryNondegenerateContactKind()
    {
        Assert.Equal(SegmentIntersectionKind.SharedEndpoint,
            GraphGeometry.IntersectSegments(new(0f, 0f), new(10f, 0f), new(10f, 0f), new(10f, 10f)));
        Assert.Equal(SegmentIntersectionKind.CollinearOverlap,
            GraphGeometry.IntersectSegments(
                new(0f, 0f), new(1e8f, 0f),
                new(5e7f, 0.00005f), new(1.5e8f, 0.00005f)));
        Assert.Equal(SegmentIntersectionKind.EndpointOnInterior,
            GraphGeometry.IntersectSegments(new(0f, 0f), new(10f, 0f), new(5f, 0f), new(5f, 10f)));
        Assert.Equal(SegmentIntersectionKind.Proper,
            GraphGeometry.IntersectSegments(new(0f, 0f), new(10f, 10f), new(0f, 10f), new(10f, 0f)));
        Assert.Equal(SegmentIntersectionKind.CollinearOverlap,
            GraphGeometry.IntersectSegments(new(0f, 0f), new(10f, 0f), new(5f, 0f), new(15f, 0f)));
    }

    [Fact]
    public void SegmentClassificationSeparatesSharedEndpointsCrossingsAndOverlap()
    {
        // Mutation caught: treating every touching pair as a proper crossing hides endpoint exemptions.
        Assert.Equal(SegmentIntersectionKind.SharedEndpoint,
            GraphGeometry.IntersectSegments(new(0, 0), new(10, 0), new(10, 0), new(10, 10)));
        Assert.Equal(SegmentIntersectionKind.Proper,
            GraphGeometry.IntersectSegments(new(0, 0), new(10, 10), new(0, 10), new(10, 0)));
        Assert.Equal(SegmentIntersectionKind.CollinearOverlap,
            GraphGeometry.IntersectSegments(new(0, 0), new(10, 0), new(5, 0), new(15, 0)));
    }

    [Fact]
    public void SegmentClassificationSeparatesEndpointOnInteriorFromSharedEndpoint()
    {
        // Mutation caught: classifying a T-junction as SharedEndpoint would allow forbidden interior contact.
        Assert.Equal(SegmentIntersectionKind.EndpointOnInterior,
            GraphGeometry.IntersectSegments(new(0, 0), new(10, 0), new(5, 0), new(5, 10)));
    }

    [Fact]
    public void RectangleTangencyCountsAsAnIntersection()
    {
        // Mutation caught: strict interior rectangle clipping lets clearance tangencies through.
        Assert.True(GraphGeometry.SegmentIntersectsRect(
            new GraphPoint(-5f, 0f), new GraphPoint(15f, 0f), new GraphRect(0f, 0f, 10f, 10f)));
    }

    [Fact]
    public void PolylineReportsAnyTouchingSegmentAgainstObstacle()
    {
        // Mutation caught: checking only the first polyline segment misses a later obstacle collision.
        Assert.True(GraphGeometry.PolylineIntersectsRect(
            [new(0f, 20f), new(10f, 20f), new(10f, 5f)],
            new GraphRect(5f, 0f, 10f, 10f)));
    }

    [Fact]
    public void PolylineIntersectionsAreOrderedBySegmentOrdinal()
    {
        // Mutation caught: hash-backed candidate enumeration makes intersection reporting nondeterministic.
        var intersections = GraphGeometry.PolylineIntersections(
            [new(0f, 0f), new(10f, 0f), new(10f, 10f)],
            [new(5f, -5f), new(5f, 5f), new(15f, 5f)]);

        Assert.Equal(
            [(0, 0, SegmentIntersectionKind.Proper), (1, 1, SegmentIntersectionKind.Proper)],
            intersections);
    }
}
