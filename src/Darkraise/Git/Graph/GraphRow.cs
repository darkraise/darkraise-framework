namespace Darkraise.Git.Graph;

public enum GraphEdgeKind
{
    PassThrough,
    Incoming,
    Outgoing,
}

public readonly record struct GraphEdge(GraphEdgeKind Kind, int FromLane, int ToLane, int Color);

public sealed record GraphRow(int Lane, int Color, IReadOnlyList<GraphEdge> Edges, int LaneCount);
