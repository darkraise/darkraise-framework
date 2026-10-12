namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class GraphSpatialIndexTests
{
    [Fact]
    public void QueryReturnsOnlyIntersectingCellsInStableInsertionOrder()
    {
        // Mutation caught: returning a dictionary cell's traversal order makes callers nondeterministic.
        var index = new GraphSpatialIndex<string>(32f);
        index.Add("far", new GraphRect(100, 100, 10, 10));
        index.Add("first", new GraphRect(0, 0, 20, 20));
        index.Add("second", new GraphRect(16, 0, 20, 20));

        Assert.Equal(["first", "second"], index.Query(new GraphRect(8, 0, 20, 20)));
    }

    [Fact]
    public void QueryIncludesRectanglesTouchingTheQueryBoundary()
    {
        // Mutation caught: strict broad-phase overlap loses an obstacle tangent to an edge.
        var index = new GraphSpatialIndex<string>(10f);
        index.Add("touching", new GraphRect(10f, 0f, 5f, 5f));

        Assert.Equal(["touching"], index.Query(new GraphRect(0f, 0f, 10f, 5f)));
    }

    [Fact]
    public void ClearDiscardsCellsAndRestartsTheInsertionSequence()
    {
        // Mutation caught: clearing only cell buckets leaves stale entries queryable.
        var index = new GraphSpatialIndex<string>(10f);
        index.Add("old", new GraphRect(0f, 0f, 5f, 5f));
        index.Clear();
        index.Add("new", new GraphRect(0f, 0f, 5f, 5f));

        Assert.Equal(["new"], index.Query(new GraphRect(0f, 0f, 5f, 5f)));
    }

    [Fact]
    public async Task QueryFallsBackToAScanWhenTheAreaWouldOutcostTheIndex()
    {
        // Production mutation caught: a grid walk spends one lookup per cell the rectangle covers,
        // so a rectangle far larger than the indexed extent visits astronomically more cells than
        // the index holds rectangles and never returns. The answer must still be exact and ordered.
        var index = new GraphSpatialIndex<string>(128f);
        index.Add("far", new GraphRect(1_000_000f, 1_000_000f, 10f, 10f));
        index.Add("first", new GraphRect(0f, 0f, 20f, 20f));
        index.Add("second", new GraphRect(40f, 0f, 20f, 20f));

        var query = Task.Run(() => index.Query(new GraphRect(-1e9f, -1e9f, 2e9f, 2e9f)));

        Assert.True(await FinishesInTime(query), "the query walked the grid instead of scanning");
        Assert.Equal(["far", "first", "second"], await query);
    }

    [Fact]
    public async Task SparseQueryFallsBackToAScanWhenTheAreaWouldOutcostTheIndex()
    {
        // Same hazard on the sparse path, which pads its cell range and so covers even more cells.
        var index = new GraphSpatialIndex<string>(128f);
        index.Add("only", new GraphRect(0f, 0f, 20f, 20f));

        var query = Task.Run(() => index.QuerySparse(new GraphRect(-1e9f, -1e9f, 2e9f, 2e9f)));

        Assert.True(await FinishesInTime(query), "the query walked the grid instead of scanning");
        Assert.Equal(["only"], await query);
    }

    [Fact]
    public void SparseQueryIncludesEpsilonCollinearSegmentAcrossCellBoundary()
    {
        // Production mutation caught: enumerating only the query's literal cell drops an exact
        // epsilon-collinear candidate in the adjacent cell before the rectangle predicate can admit it.
        var index = new GraphSpatialIndex<string>(128f);
        var below = new GraphRect(0f, 127.99995f, 20f, 0f);
        var above = new GraphRect(0f, 128.00005f, 20f, 0f);
        index.Add("above", above);

        Assert.Equal(
            SegmentIntersectionKind.CollinearOverlap,
            GraphGeometry.IntersectSegments(
                new GraphPoint(0f, below.Y),
                new GraphPoint(20f, below.Y),
                new GraphPoint(0f, above.Y),
                new GraphPoint(20f, above.Y)
            )
        );
        Assert.Equal(["above"], index.QuerySparse(below));
    }

    private static async Task<bool> FinishesInTime(Task task)
    {
        var timeout = Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        return await Task.WhenAny(task, timeout) == task;
    }
}
