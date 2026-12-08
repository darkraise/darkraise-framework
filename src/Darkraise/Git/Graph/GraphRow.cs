namespace Darkraise.Git.Graph;

public enum GraphEdgeKind
{
    PassThrough,
    Incoming,
    Outgoing,
}

public readonly record struct GraphEdge(GraphEdgeKind Kind, int FromLane, int ToLane, int Color);

public sealed record GraphRow(int Lane, int Color, IReadOnlyList<GraphEdge> Edges, int LaneCount)
{
    internal GraphRow(int lane, int color, IReadOnlyList<GraphEdge> edges, int laneCount, GraphBlock block, int blockIndex)
        : this(lane, color, edges, laneCount)
    {
        Block = block;
        BlockIndex = blockIndex;
    }

    public GraphBlock? Block { get; }

    public int BlockIndex { get; }

    public void GetPassThrough(List<GraphLane> lanes)
    {
        ArgumentNullException.ThrowIfNull(lanes);

        if (Block is null)
            lanes.Clear();
        else
            Block.GetPassThrough(BlockIndex, lanes);
    }
}
