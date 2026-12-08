using Darkraise.Git.Graph;

namespace Darkraise.Tests.Git;

// Input must be in topological order (children before parents), as `git log --topo-order` emits it.
internal sealed class ReferenceLaneLayout
{
    private readonly List<string?> _lanes = [];
    private readonly List<int> _colors = [];
    private int _nextColor;

    public static IReadOnlyList<GraphRow> Compute(IEnumerable<(string Sha, IReadOnlyList<string> Parents)> commits)
    {
        ArgumentNullException.ThrowIfNull(commits);

        var builder = new ReferenceLaneLayout();
        var rows = new List<GraphRow>();
        foreach (var (sha, parents) in commits)
            rows.Add(builder.Add(sha, parents));
        return rows;
    }

    public GraphRow Add(string sha, IReadOnlyList<string> parents)
    {
        ArgumentNullException.ThrowIfNull(sha);
        ArgumentNullException.ThrowIfNull(parents);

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

        for (var j = 0; j < _lanes.Count; j++)
        {
            if (_lanes[j] is not null)
                edges.Add(new GraphEdge(GraphEdgeKind.PassThrough, j, j, _colors[j]));
        }

        if (parents.Count > 0)
        {
            _lanes[lane] = parents[0];
            _colors[lane] = color;
            edges.Add(new GraphEdge(GraphEdgeKind.Outgoing, lane, lane, color));

            for (var p = 1; p < parents.Count; p++)
            {
                var target = _lanes.IndexOf(parents[p]);
                if (target < 0)
                {
                    target = FreeLane();
                    _lanes[target] = parents[p];
                    _colors[target] = _nextColor++;
                }
                edges.Add(new GraphEdge(GraphEdgeKind.Outgoing, lane, target, _colors[target]));
            }
        }

        var maxLane = lane;
        foreach (var edge in edges)
            maxLane = Math.Max(maxLane, Math.Max(edge.FromLane, edge.ToLane));

        while (_lanes.Count > 0 && _lanes[^1] is null)
        {
            _lanes.RemoveAt(_lanes.Count - 1);
            _colors.RemoveAt(_colors.Count - 1);
        }

        return new GraphRow(lane, color, edges, maxLane + 1);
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
