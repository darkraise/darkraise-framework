namespace Darkraise.Git.Graph;

/// <summary>A lane that passes straight through a row, and the color its line is drawn in.</summary>
public readonly record struct GraphLane(int Lane, int Color);

/// <summary>
/// The builder fills a block in row order on one thread while other threads replay rows it already returned. No lock is
/// needed: a row reads only the start lanes and the entries written before the builder returned it, an entry is never
/// rewritten, the arrays never grow, and no entry's edge array is written after it is set, so handing the row to another thread
/// publishes everything that row reads.
/// </summary>
public sealed class GraphBlock
{
    /// <summary>The number of rows one block holds.</summary>
    public const int Capacity = 64;

    private readonly GraphLane[] _start;
    private readonly GraphEdge[][] _edges = new GraphEdge[Capacity][];

    internal GraphBlock(GraphLane[] start) => _start = start;

    // The row's own edge array is its entry: incoming edges close their from-lanes, and an outgoing edge opens its
    // to-lane unless that lane is already occupied (a merge parent that already had a lane).
    internal void Set(int index, GraphEdge[] edges) => _edges[index] = edges;

    internal GraphEdge[] Edges(int index) => _edges[index];

    internal void GetPassThrough(int index, List<GraphLane> lanes)
    {
        lanes.Clear();
        lanes.AddRange(_start);
        for (var row = 0; row < index; row++)
        {
            var edges = _edges[row];
            Close(edges, lanes);
            foreach (var edge in edges)
            {
                if (edge.Kind != GraphEdgeKind.Outgoing)
                    continue;
                var at = Find(lanes, edge.ToLane);
                if (at < 0)
                    lanes.Insert(~at, new GraphLane(edge.ToLane, edge.Color));
            }
        }
        Close(_edges[index], lanes);
    }

    private static void Close(GraphEdge[] edges, List<GraphLane> lanes)
    {
        foreach (var edge in edges)
        {
            if (edge.Kind == GraphEdgeKind.Incoming)
                lanes.RemoveAt(Find(lanes, edge.FromLane));
        }
    }

    // The index of the lane in the ascending list, or the complement of where it would be inserted.
    private static int Find(List<GraphLane> lanes, int lane)
    {
        int low = 0,
            high = lanes.Count - 1;
        while (low <= high)
        {
            var middle = low + ((high - low) >> 1);
            var value = lanes[middle].Lane;
            if (value == lane)
                return middle;
            if (value < lane)
                low = middle + 1;
            else
                high = middle - 1;
        }
        return ~low;
    }
}
