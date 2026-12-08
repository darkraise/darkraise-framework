namespace Darkraise.Git.Graph;

public readonly record struct GraphLane(int Lane, int Color);

// The builder fills a block in row order on one thread while other threads replay rows it already returned. No lock is
// needed: a row reads only the start lanes and the entries written before the builder returned it, an entry is never
// rewritten, the arrays never grow, and each entry's arrays are immutable, so handing the row to another thread
// publishes everything that row reads.
public sealed class GraphBlock
{
    public const int Capacity = 64;

    private readonly GraphLane[] _start;
    private readonly int[][] _closes = new int[Capacity][];
    private readonly GraphLane[][] _opens = new GraphLane[Capacity][];

    internal GraphBlock(GraphLane[] start) => _start = start;

    internal void Set(int index, int[] closes, GraphLane[] opens)
    {
        _closes[index] = closes;
        _opens[index] = opens;
    }

    internal void GetPassThrough(int index, List<GraphLane> lanes)
    {
        lanes.Clear();
        lanes.AddRange(_start);
        for (var row = 0; row < index; row++)
        {
            foreach (var lane in _closes[row])
                lanes.RemoveAt(Find(lanes, lane));
            foreach (var open in _opens[row])
                lanes.Insert(~Find(lanes, open.Lane), open);
        }
        foreach (var lane in _closes[index])
            lanes.RemoveAt(Find(lanes, lane));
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
