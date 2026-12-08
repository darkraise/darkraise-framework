using System.Threading.Channels;
using Darkraise.Git.Graph;

namespace Darkraise.Tests.Git;

public sealed class GraphBlockTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(0)]
    public void Replayed_pass_through_lanes_equal_the_reference_rows(int seed)
    {
        var commits = seed == 0 ? LaneFixtures.ThreeHundredLanes() : LaneFixtures.RandomDag(seed, 2000);

        var rows = LaneLayoutBuilder.Compute(commits);
        var reference = ReferenceLaneLayout.Compute(commits);

        Assert.Equal(reference.Count, rows.Count);
        Assert.True(rows.Count > 65);
        Assert.NotEqual(0, rows.Count % GraphBlock.Capacity);
        var lanes = new List<GraphLane>();
        for (var i = 0; i < rows.Count; i++)
        {
            Assert.Equal(reference[i].Lane, rows[i].Lane);
            Assert.Equal(reference[i].Color, rows[i].Color);
            Assert.Equal(reference[i].LaneCount, rows[i].LaneCount);
            Assert.Equal(Crossing(reference[i]), Crossing(rows[i]));
            rows[i].GetPassThrough(lanes);
            Assert.Equal(PassThrough(reference[i]), lanes);
        }
    }

    [Fact]
    public void A_row_s_lanes_do_not_change_when_later_rows_are_added()
    {
        var builder = new LaneLayoutBuilder();
        var rows = new List<GraphRow>();
        var captured = new List<GraphLane[]>();
        var lanes = new List<GraphLane>();
        foreach (var (sha, parents) in LaneFixtures.ThreeHundredLanes())
        {
            var row = builder.Add(sha, parents);
            row.GetPassThrough(lanes);
            rows.Add(row);
            captured.Add([.. lanes]);
        }

        foreach (var (sha, parents) in LaneFixtures.RandomDag(7, 10_000))
            builder.Add(sha, parents);

        Assert.Contains(captured, list => list.Length == 299);
        for (var i = 0; i < rows.Count; i++)
        {
            rows[i].GetPassThrough(lanes);
            Assert.Equal(captured[i], lanes);
        }
    }

    [Fact]
    public async Task A_reader_replays_posted_rows_while_the_builder_fills_the_block()
    {
        var commits = LaneFixtures.RandomDag(3, 100_000);
        var reference = ReferenceLaneLayout.Compute(commits);
        var channel = Channel.CreateUnbounded<GraphRow>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });

        var writer = Task.Run(() =>
        {
            var builder = new LaneLayoutBuilder();
            foreach (var (sha, parents) in commits)
                channel.Writer.TryWrite(builder.Add(sha, parents));
            channel.Writer.Complete();
        });
        var reader = Task.Run(async () =>
        {
            var random = new Random(11);
            var received = new List<GraphRow>(commits.Count);
            var lanes = new List<GraphLane>();
            await foreach (var row in channel.Reader.ReadAllAsync())
            {
                received.Add(row);
                var index = received.Count - 1;
                row.GetPassThrough(lanes);
                Assert.Equal(PassThrough(reference[index]), lanes);

                var earlier = random.Next(received.Count);
                received[earlier].GetPassThrough(lanes);
                Assert.Equal(PassThrough(reference[earlier]), lanes);
            }
            return received.Count;
        });

        await Task.WhenAll(writer, reader);
        Assert.Equal(commits.Count, await reader);
    }

    [Fact]
    public void A_hand_built_row_has_no_block_and_no_lanes()
    {
        var row = new GraphRow(0, 0, [], 1);
        var lanes = new List<GraphLane> { new(1, 1), new(2, 2) };

        row.GetPassThrough(lanes);

        Assert.Null(row.Block);
        Assert.Equal(0, row.BlockIndex);
        Assert.Empty(lanes);
    }

    [Fact]
    public void A_block_holds_at_most_its_capacity()
    {
        var rows = LaneLayoutBuilder.Compute(LaneFixtures.RandomDag(5, 200));

        Assert.Equal(64, GraphBlock.Capacity);
        Assert.NotNull(rows[0].Block);
        for (var i = 0; i < 64; i++)
        {
            Assert.Same(rows[0].Block, rows[i].Block);
            Assert.Equal(i, rows[i].BlockIndex);
        }
        Assert.NotNull(rows[64].Block);
        Assert.NotSame(rows[0].Block, rows[64].Block);
        Assert.Equal(0, rows[64].BlockIndex);
        Assert.Same(rows[64].Block, rows[127].Block);
        Assert.Equal(63, rows[127].BlockIndex);
        Assert.NotSame(rows[64].Block, rows[128].Block);
    }

    private static GraphEdge[] Crossing(GraphRow row) => [.. row.Edges.Where(edge => edge.Kind != GraphEdgeKind.PassThrough)];

    private static GraphLane[] PassThrough(GraphRow row) =>
        [
            .. row
                .Edges.Where(edge => edge.Kind == GraphEdgeKind.PassThrough)
                .Select(edge => new GraphLane(edge.FromLane, edge.Color))
                .OrderBy(lane => lane.Lane),
        ];
}
