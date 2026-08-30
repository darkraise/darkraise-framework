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

        var (x0, x1, y0, y1) = CellRange(area);
        if (GridIsDearerThanScan(x0, x1, y0, y1))
            return Scan(area);

        var seen = new HashSet<int>();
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

        var (x0, x1, y0, y1) = CellRange(area, GraphGeometry.Epsilon);
        if (GridIsDearerThanScan(x0, x1, y0, y1))
            return Scan(area);

        var seen = new HashSet<int>();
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

    /// <summary>
    /// Whether walking the grid would cost more than reading every entry. A grid walk spends one
    /// lookup per cell the rectangle covers, so its cost tracks the rectangle's AREA rather than
    /// the number of results: a query far larger than the indexed extent — an edge's bounding box
    /// across a big drawing, say — visits more cells than the index holds rectangles. Falling back
    /// keeps a query from ever costing more than the linear scan the index exists to replace.
    /// </summary>
    private bool GridIsDearerThanScan(int x0, int x1, int y0, int y1)
    {
        long columns = (long)x1 - x0 + 1;
        long rows = (long)y1 - y0 + 1;
        // Compared before multiplying: either side alone can already exceed the entry count, and
        // the product of two unclamped cell spans would overflow.
        return columns <= 0
            || rows <= 0
            || columns > _entries.Count
            || rows > _entries.Count
            || columns * rows > _entries.Count;
    }

    /// <summary>Every entry touching the area, in insertion order — the fallback the grid replaces.</summary>
    private List<T> Scan(GraphRect area)
    {
        var results = new List<T>();
        foreach (var entry in _entries)
        {
            if (RectanglesIntersect(entry.Bounds, area))
                results.Add(entry.Value);
        }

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

    private static bool RectanglesIntersect(GraphRect a, GraphRect b) => a.Overlaps(b);

    private readonly record struct Entry(T Value, GraphRect Bounds);
}
