namespace Darkraise.Git.Graph;

// Input must be in topological order (children before parents), as `git log --topo-order` emits it.
public sealed class LaneLayoutBuilder
{
    private readonly List<string?> _lanes = [];
    private readonly List<int> _colors = [];
    private int _nextColor;
    private readonly List<int> _closes = [];
    private readonly List<GraphLane> _opens = [];
    private GraphBlock? _block;
    private int _blockIndex;

    public static IReadOnlyList<GraphRow> Compute(IEnumerable<(string Sha, IReadOnlyList<string> Parents)> commits)
    {
        ArgumentNullException.ThrowIfNull(commits);

        var builder = new LaneLayoutBuilder();
        var rows = new List<GraphRow>();
        foreach (var (sha, parents) in commits)
            rows.Add(builder.Add(sha, parents));
        return rows;
    }

    public GraphRow Add(string sha, IReadOnlyList<string> parents)
    {
        ArgumentNullException.ThrowIfNull(sha);
        ArgumentNullException.ThrowIfNull(parents);

        if (_block is null || _blockIndex == GraphBlock.Capacity)
        {
            _block = new GraphBlock(ActiveLanes());
            _blockIndex = 0;
        }
        _closes.Clear();
        _opens.Clear();

        var edges = new List<GraphEdge>();
        var lane = -1;
        for (var i = 0; i < _lanes.Count; i++)
        {
            if (_lanes[i] != sha)
                continue;
            if (lane < 0)
                lane = i;
            edges.Add(new GraphEdge(GraphEdgeKind.Incoming, i, lane, _colors[i]));
            _lanes[i] = null;
            _closes.Add(i);
        }

        int color;
        if (lane < 0)
        {
            lane = FreeLane();
            color = _nextColor++;
        }
        else
        {
            color = _colors[lane];
        }

        var maxLane = lane;
        for (var j = _lanes.Count - 1; j > maxLane; j--)
        {
            if (_lanes[j] is not null)
            {
                maxLane = j;
                break;
            }
        }

        if (parents.Count > 0)
        {
            _lanes[lane] = parents[0];
            _colors[lane] = color;
            edges.Add(new GraphEdge(GraphEdgeKind.Outgoing, lane, lane, color));
            _opens.Add(new GraphLane(lane, color));

            for (var p = 1; p < parents.Count; p++)
            {
                var target = _lanes.IndexOf(parents[p]);
                if (target < 0)
                {
                    target = FreeLane();
                    _lanes[target] = parents[p];
                    _colors[target] = _nextColor++;
                    _opens.Add(new GraphLane(target, _colors[target]));
                }
                edges.Add(new GraphEdge(GraphEdgeKind.Outgoing, lane, target, _colors[target]));
            }
        }

        foreach (var edge in edges)
            maxLane = Math.Max(maxLane, Math.Max(edge.FromLane, edge.ToLane));

        while (_lanes.Count > 0 && _lanes[^1] is null)
        {
            _lanes.RemoveAt(_lanes.Count - 1);
            _colors.RemoveAt(_colors.Count - 1);
        }

        _block.Set(_blockIndex, _closes.Count == 0 ? [] : [.. _closes], _opens.Count == 0 ? [] : [.. _opens]);
        return new GraphRow(lane, color, edges, maxLane + 1, _block, _blockIndex++);
    }

    private GraphLane[] ActiveLanes()
    {
        var count = 0;
        foreach (var sha in _lanes)
        {
            if (sha is not null)
                count++;
        }
        if (count == 0)
            return [];

        var lanes = new GraphLane[count];
        count = 0;
        for (var i = 0; i < _lanes.Count; i++)
        {
            if (_lanes[i] is not null)
                lanes[count++] = new GraphLane(i, _colors[i]);
        }
        return lanes;
    }

    private int FreeLane()
    {
        var index = _lanes.IndexOf(null);
        if (index >= 0)
            return index;

        _lanes.Add(null);
        _colors.Add(0);
        return _lanes.Count - 1;
    }
}
