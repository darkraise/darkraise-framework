using Darkraise.Git.Graph;

namespace Darkraise.Tests.Git;

public sealed class LaneLayoutBuilderTests
{
    private static (string Sha, IReadOnlyList<string> Parents) C(string sha, params string[] parents) => (sha, parents);

    private static GraphEdge In(int from, int to, int color) => new(GraphEdgeKind.Incoming, from, to, color);

    private static GraphEdge Pass(int lane, int color) => new(GraphEdgeKind.PassThrough, lane, lane, color);

    private static GraphEdge Out(int from, int to, int color) => new(GraphEdgeKind.Outgoing, from, to, color);

    private static void AssertRow(GraphRow row, int lane, int color, int laneCount, params GraphEdge[] edges)
    {
        Assert.Equal(lane, row.Lane);
        Assert.Equal(color, row.Color);
        Assert.Equal(laneCount, row.LaneCount);
        Assert.Equal(edges.Where(edge => edge.Kind != GraphEdgeKind.PassThrough), row.Edges);
        var lanes = new List<GraphLane>();
        row.GetPassThrough(lanes);
        Assert.Equal(
            edges.Where(edge => edge.Kind == GraphEdgeKind.PassThrough).Select(edge => new GraphLane(edge.FromLane, edge.Color)),
            lanes
        );
    }

    [Fact]
    public void A_long_lived_lane_is_counted_but_not_emitted()
    {
        // m merges x; x's lane stays open while a, b and c, which do not touch it, take lane 0.
        var rows = LaneLayoutBuilder.Compute([C("m", "a", "x"), C("a", "b"), C("b", "c"), C("c", "x"), C("x")]);

        var lanes = new List<GraphLane>();
        foreach (var row in rows.Skip(1).Take(3))
        {
            Assert.Equal(2, row.LaneCount);
            Assert.DoesNotContain(row.Edges, edge => edge.Kind == GraphEdgeKind.PassThrough);
            row.GetPassThrough(lanes);
            Assert.Equal(new[] { new GraphLane(1, rows[0].Edges[1].Color) }, lanes);
        }
    }

    [Fact]
    public void A_criss_cross_merge_keeps_both_merge_lanes_until_the_shared_ancestors()
    {
        // m2 merges a1 into b1's line and m1 merges b1 into a1's line: both share a1 and b1 as parents.
        var rows = LaneLayoutBuilder.Compute([C("m2", "b1", "a1"), C("m1", "a1", "b1"), C("b1", "o"), C("a1", "o"), C("o")]);

        AssertRow(rows[0], 0, 0, 2, Out(0, 0, 0), Out(0, 1, 1));
        AssertRow(rows[1], 2, 2, 3, Pass(0, 0), Pass(1, 1), Out(2, 2, 2), Out(2, 0, 0));
        AssertRow(rows[2], 0, 0, 3, In(0, 0, 0), Pass(1, 1), Pass(2, 2), Out(0, 0, 0));
        AssertRow(rows[3], 1, 1, 3, In(1, 1, 1), In(2, 1, 2), Pass(0, 0), Out(1, 1, 1));
        AssertRow(rows[4], 0, 0, 2, In(0, 0, 0), In(1, 0, 1));
    }

    [Fact]
    public void A_linear_history_stays_in_lane_zero()
    {
        var rows = LaneLayoutBuilder.Compute([C("a", "b"), C("b", "c"), C("c")]);

        AssertRow(rows[0], 0, 0, 1, Out(0, 0, 0));
        AssertRow(rows[1], 0, 0, 1, In(0, 0, 0), Out(0, 0, 0));
        AssertRow(rows[2], 0, 0, 1, In(0, 0, 0));
    }

    [Fact]
    public void A_merge_opens_a_lane_that_converges_on_the_common_parent()
    {
        var rows = LaneLayoutBuilder.Compute([C("m", "b", "c"), C("c", "a"), C("b", "a"), C("a")]);

        AssertRow(rows[0], 0, 0, 2, Out(0, 0, 0), Out(0, 1, 1));
        AssertRow(rows[1], 1, 1, 2, In(1, 1, 1), Pass(0, 0), Out(1, 1, 1));
        AssertRow(rows[2], 0, 0, 2, In(0, 0, 0), Pass(1, 1), Out(0, 0, 0));
        AssertRow(rows[3], 0, 0, 2, In(0, 0, 0), In(1, 0, 1));
    }

    [Fact]
    public void An_octopus_merge_opens_one_lane_per_extra_parent()
    {
        var rows = LaneLayoutBuilder.Compute([C("o", "p1", "p2", "p3"), C("p3"), C("p2"), C("p1")]);

        AssertRow(rows[0], 0, 0, 3, Out(0, 0, 0), Out(0, 1, 1), Out(0, 2, 2));
        AssertRow(rows[1], 2, 2, 3, In(2, 2, 2), Pass(0, 0), Pass(1, 1));
        AssertRow(rows[2], 1, 1, 2, In(1, 1, 1), Pass(0, 0));
        AssertRow(rows[3], 0, 0, 1, In(0, 0, 0));
    }

    [Fact]
    public void Two_children_of_one_parent_converge()
    {
        var rows = LaneLayoutBuilder.Compute([C("c1", "p"), C("c2", "p"), C("p")]);

        AssertRow(rows[0], 0, 0, 1, Out(0, 0, 0));
        AssertRow(rows[1], 1, 1, 2, Pass(0, 0), Out(1, 1, 1));
        AssertRow(rows[2], 0, 0, 2, In(0, 0, 0), In(1, 0, 1));
    }

    [Fact]
    public void Unrelated_roots_reuse_lane_zero_with_new_colors()
    {
        var rows = LaneLayoutBuilder.Compute([C("x"), C("y")]);

        AssertRow(rows[0], 0, 0, 1);
        AssertRow(rows[1], 0, 1, 1);
    }

    [Fact]
    public void A_merge_parent_already_in_a_lane_is_joined_not_duplicated()
    {
        var rows = LaneLayoutBuilder.Compute([C("t", "a"), C("m", "b", "a"), C("b", "a"), C("a")]);

        AssertRow(rows[1], 1, 1, 2, Pass(0, 0), Out(1, 1, 1), Out(1, 0, 0));
        AssertRow(rows[2], 1, 1, 2, In(1, 1, 1), Pass(0, 0), Out(1, 1, 1));
        AssertRow(rows[3], 0, 0, 2, In(0, 0, 0), In(1, 0, 1));
    }
}
