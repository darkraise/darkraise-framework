namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// A deterministic uniform-grid broad phase for graph rectangles. Queries always return values in
/// insertion order, independent of dictionary traversal order.
/// </summary>
internal sealed class GraphSpatialIndex<T>
{
    private readonly float _cellSize;
    private readonly Dictionary<(int X, int Y), List<int>> _cells = [];
    private readonly List<Entry> _entries = [];

    public GraphSpatialIndex(float cellSize)
    {
        if (cellSize <= 0f || float.IsNaN(cellSize) || float.IsInfinity(cellSize))
            throw new ArgumentOutOfRangeException(nameof(cellSize));

        _cellSize = cellSize;
    }

    /// <summary>Adds a value to every uniform-grid cell touched by its rectangle.</summary>
    public void Add(T value, GraphRect bounds)
    {
        int ordinal = _entries.Count;
        _entries.Add(new Entry(value, bounds));
        var (x0, x1, y0, y1) = CellRange(bounds);
        for (int x = x0; x <= x1; x++)
        {
            for (int y = y0; y <= y1; y++)
            {
                var cell = (x, y);
                if (!_cells.TryGetValue(cell, out var ordinals))
                    _cells[cell] = ordinals = [];
                ordinals.Add(ordinal);
            }
        }
    }

    /// <summary>Removes every value and cell from the index.</summary>
    public void Clear()
    {
        _cells.Clear();
        _entries.Clear();
    }

    /// <summary>Returns every rectangle touching the query rectangle in insertion order.</summary>
    public IReadOnlyList<T> Query(GraphRect area)
    {
        if (_entries.Count == 0)
            return [];

        var seen = new HashSet<int>();
        var (x0, x1, y0, y1) = CellRange(area);
        for (int x = x0; x <= x1; x++)
        {
            for (int y = y0; y <= y1; y++)
            {
                if (!_cells.TryGetValue((x, y), out var ordinals))
                    continue;

                foreach (int ordinal in ordinals)
                    seen.Add(ordinal);
            }
        }

        var ordered = seen.ToList();
        ordered.Sort();
        var results = new List<T>(ordered.Count);
        foreach (int ordinal in ordered)
        {
            if (RectanglesIntersect(_entries[ordinal].Bounds, area))
                results.Add(_entries[ordinal].Value);
        }

        return results;
    }

    /// <summary>Output-sensitive deterministic query for sparse segment indexes.</summary>
    internal IReadOnlyList<T> QuerySparse(GraphRect area)
    {
        if (_entries.Count == 0)
            return [];

        var seen = new HashSet<int>();
        var (x0, x1, y0, y1) = CellRange(area, GraphGeometry.Epsilon);
        for (int x = x0; x <= x1; x++)
        {
            for (int y = y0; y <= y1; y++)
            {
                if (!_cells.TryGetValue((x, y), out var ordinals))
                    continue;
                foreach (int ordinal in ordinals)
                    seen.Add(ordinal);
            }
        }

        var ordered = seen.ToList();
        ordered.Sort();
        var results = new List<T>(ordered.Count);
        foreach (int ordinal in ordered)
            if (RectanglesIntersect(_entries[ordinal].Bounds, area))
                results.Add(_entries[ordinal].Value);
        return results;
    }

    private (int X0, int X1, int Y0, int Y1) CellRange(GraphRect rect, float padding = 0f)
    {
        float minX = MathF.Min(rect.X, rect.Right) - padding;
        float maxX = MathF.Max(rect.X, rect.Right) + padding;
        float minY = MathF.Min(rect.Y, rect.Bottom) - padding;
        float maxY = MathF.Max(rect.Y, rect.Bottom) + padding;
        return (
            (int)MathF.Floor(minX / _cellSize),
            (int)MathF.Floor(maxX / _cellSize),
            (int)MathF.Floor(minY / _cellSize),
            (int)MathF.Floor(maxY / _cellSize));
    }

    private static bool RectanglesIntersect(GraphRect a, GraphRect b)
    {
        float aMinX = MathF.Min(a.X, a.Right);
        float aMaxX = MathF.Max(a.X, a.Right);
        float aMinY = MathF.Min(a.Y, a.Bottom);
        float aMaxY = MathF.Max(a.Y, a.Bottom);
        float bMinX = MathF.Min(b.X, b.Right);
        float bMaxX = MathF.Max(b.X, b.Right);
        float bMinY = MathF.Min(b.Y, b.Bottom);
        float bMaxY = MathF.Max(b.Y, b.Bottom);
        return aMinX <= bMaxX + GraphGeometry.Epsilon && bMinX <= aMaxX + GraphGeometry.Epsilon
            && aMinY <= bMaxY + GraphGeometry.Epsilon && bMinY <= aMaxY + GraphGeometry.Epsilon;
    }

    private readonly record struct Entry(T Value, GraphRect Bounds);
}
