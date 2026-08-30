namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// A spatial hash for the stress relaxation: points live in one cell each, segments in every cell
/// they pass through (sampled every half cell along their length, so cost follows length, not
/// bounding area). Queries return ascending, deduplicated ids, and the grid is never enumerated —
/// a drawing that depended on hash order would differ between processes.
/// </summary>
internal sealed class PointGrid(float cell)
{
    private readonly float _cell = MathF.Max(cell, 1e-3f);

    private readonly Dictionary<(int, int), List<int>> _points = [];

    private readonly Dictionary<(int, int), List<int>> _segments = [];

    public void Clear()
    {
        _points.Clear();
        _segments.Clear();
    }

    public void AddPoint(int id, float x, float y) => Add(_points, Cell(x, y), id);

    public void AddSegment(int id, float x1, float y1, float x2, float y2)
    {
        float dx = x2 - x1;
        float dy = y2 - y1;
        float length = MathF.Sqrt((dx * dx) + (dy * dy));
        int steps = Math.Max(1, (int)MathF.Ceiling(length / (_cell / 2f)));
        (int, int) last = (int.MinValue, int.MinValue);
        for (int i = 0; i <= steps; i++)
        {
            float t = (float)i / steps;
            var c = Cell(x1 + (dx * t), y1 + (dy * t));
            if (c == last)
                continue;
            last = c;
            Add(_segments, c, id);
        }
    }

    public void QueryPoints(float x, float y, float radius, List<int> into) => Query(_points, x, y, radius, into);

    public void QuerySegments(float x, float y, float radius, List<int> into) => Query(_segments, x, y, radius, into);

    private void Query(Dictionary<(int, int), List<int>> store, float x, float y, float radius, List<int> into)
    {
        into.Clear();
        var (cx0, cy0) = Cell(x - radius, y - radius);
        var (cx1, cy1) = Cell(x + radius, y + radius);
        for (int cx = cx0; cx <= cx1; cx++)
        {
            for (int cy = cy0; cy <= cy1; cy++)
            {
                if (store.TryGetValue((cx, cy), out var ids))
                    into.AddRange(ids);
            }
        }
        if (into.Count < 2)
            return;
        into.Sort();
        int write = 1;
        for (int read = 1; read < into.Count; read++)
        {
            if (into[read] != into[write - 1])
                into[write++] = into[read];
        }
        into.RemoveRange(write, into.Count - write);
    }

    private (int, int) Cell(float x, float y) => ((int)MathF.Floor(x / _cell), (int)MathF.Floor(y / _cell));

    private static void Add(Dictionary<(int, int), List<int>> store, (int, int) cell, int id)
    {
        if (!store.TryGetValue(cell, out var ids))
            store[cell] = ids = [];
        ids.Add(id);
    }
}
