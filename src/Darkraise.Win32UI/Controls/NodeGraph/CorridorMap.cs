namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The free space between the node rectangles, as two decompositions: vertical cells (one per
/// free interval of a strip between consecutive x boundaries, merged across strips while the
/// interval stays the same within the margin) hold vertical runs, horizontal cells hold
/// horizontal runs. A merged cell takes the intersection of the intervals it merged, so it never
/// enters an obstacle. Cells too narrow to hold a lane are dropped. Obstacles are the rectangles
/// grown by the margin; nothing routed comes closer to a card than that.
/// </summary>
internal sealed class CorridorMap
{
    /// <summary>Free space is kept this far beyond the outermost obstacle so a route can go round the drawing.</summary>
    [ThemeExempt("routing geometry in graph units: room round the drawing for a route, not themed chrome")]
    internal const float OuterPadding = 64f;

    internal readonly record struct Cell(GraphRect Rect, bool Vertical);

    private readonly RectGrid _cellGrid;

    private readonly RectGrid _obstacleGrid;

    private readonly List<int> _scratch = [];

    private CorridorMap(IReadOnlyList<GraphRect> obstacles, float margin, GraphRect bounds, IReadOnlyList<Cell> cells)
    {
        Obstacles = obstacles;
        Margin = margin;
        Bounds = bounds;
        Cells = cells;
        _cellGrid = new RectGrid(cells.Select(c => c.Rect).ToList(), bounds);
        _obstacleGrid = new RectGrid(obstacles, bounds);
        Adjacent = BuildAdjacency();
    }

    /// <summary>The input rectangles grown by <see cref="Margin"/>; the index is the obstacle id.</summary>
    internal IReadOnlyList<GraphRect> Obstacles { get; }

    internal float Margin { get; }

    internal GraphRect Bounds { get; }

    /// <summary>Vertical cells first, then horizontal; the index is the cell id.</summary>
    internal IReadOnlyList<Cell> Cells { get; }

    internal static GraphRect Grow(GraphRect r, float by) => new(r.X - by, r.Y - by, r.Width + (2f * by), r.Height + (2f * by));

    internal static bool Contains(GraphRect r, GraphPoint p) => p.X >= r.X && p.X <= r.Right && p.Y >= r.Y && p.Y <= r.Bottom;

    internal static CorridorMap Build(IReadOnlyList<GraphRect> rects, float margin)
    {
        ArgumentNullException.ThrowIfNull(rects);
        var grown = new List<GraphRect>(rects.Count);
        foreach (var r in rects)
            grown.Add(Grow(r, margin));

        GraphRect bounds;
        if (grown.Count == 0)
        {
            bounds = new GraphRect(-OuterPadding, -OuterPadding, 2f * OuterPadding, 2f * OuterPadding);
        }
        else
        {
            bounds = grown[0];
            foreach (var r in grown)
                bounds = bounds.Union(r);
            bounds = Grow(bounds, OuterPadding);
        }

        var cells = new List<Cell>();
        foreach (var rect in Sweep(grown, bounds, margin))
            cells.Add(new Cell(rect, true));
        var transposed = grown.Select(Transpose).ToList();
        foreach (var rect in Sweep(transposed, Transpose(bounds), margin))
            cells.Add(new Cell(Transpose(rect), false));
        return new CorridorMap(grown, margin, bounds, cells);
    }

    private static GraphRect Transpose(GraphRect r) => new(r.Y, r.X, r.Height, r.Width);

    /// <summary>
    /// Vertical cells of <paramref name="rects"/>: the sorted distinct x boundaries cut the plane
    /// into strips; a strip's free y intervals are the complement of the obstacles covering it;
    /// an interval that matches an open cell's original interval within the margin extends that
    /// cell (taking the intersection), otherwise it opens a new one.
    /// </summary>
    private static List<GraphRect> Sweep(List<GraphRect> rects, GraphRect bounds, float margin)
    {
        var xs = new SortedSet<float> { bounds.X, bounds.Right };
        foreach (var r in rects)
        {
            xs.Add(r.X);
            xs.Add(r.Right);
        }

        var boundaries = xs.ToArray();
        var byLeft = Enumerable.Range(0, rects.Count).OrderBy(i => rects[i].X).ThenBy(i => i).ToList();
        var active = new List<int>();
        var open = new List<(float Top, float Bottom, float OriginalTop, float OriginalBottom, float Left)>();
        var result = new List<GraphRect>();
        var blocked = new List<(float Top, float Bottom)>();
        var free = new List<(float Top, float Bottom)>();
        int next = 0;

        void Close((float Top, float Bottom, float OriginalTop, float OriginalBottom, float Left) cell, float right)
        {
            float width = right - cell.Left;
            float height = cell.Bottom - cell.Top;
            if (width >= 2f * margin && height > 0f)
                result.Add(new GraphRect(cell.Left, cell.Top, width, height));
        }

        for (int i = 0; i + 1 < boundaries.Length; i++)
        {
            float left = boundaries[i];
            float right = boundaries[i + 1];
            if (right - left <= 0f)
                continue;

            while (next < byLeft.Count && rects[byLeft[next]].X <= left)
                active.Add(byLeft[next++]);
            active.RemoveAll(r => rects[r].Right <= left);

            blocked.Clear();
            foreach (int r in active)
                blocked.Add((rects[r].Y, rects[r].Bottom));
            blocked.Sort();

            free.Clear();
            float cursor = bounds.Y;
            foreach (var (top, bottom) in blocked)
            {
                if (top > cursor)
                    free.Add((cursor, top));
                cursor = MathF.Max(cursor, bottom);
            }

            if (cursor < bounds.Bottom)
                free.Add((cursor, bounds.Bottom));

            var stillOpen = new List<(float Top, float Bottom, float OriginalTop, float OriginalBottom, float Left)>();
            foreach (var (top, bottom) in free)
            {
                int match = -1;
                for (int o = 0; o < open.Count; o++)
                {
                    if (MathF.Abs(open[o].OriginalTop - top) <= margin && MathF.Abs(open[o].OriginalBottom - bottom) <= margin)
                    {
                        match = o;
                        break;
                    }
                }

                if (match >= 0)
                {
                    var cell = open[match];
                    open.RemoveAt(match);
                    stillOpen.Add(
                        (
                            MathF.Max(cell.Top, top),
                            MathF.Min(cell.Bottom, bottom),
                            cell.OriginalTop,
                            cell.OriginalBottom,
                            cell.Left
                        )
                    );
                }
                else
                {
                    stillOpen.Add((top, bottom, top, bottom, left));
                }
            }

            foreach (var cell in open)
                Close(cell, left);
            open = stillOpen;
        }

        foreach (var cell in open)
            Close(cell, boundaries[^1]);
        return result;
    }

    /// <summary>The lowest-indexed cell of the given axis whose rectangle contains <paramref name="p"/>, or -1.</summary>
    internal int CellAt(GraphPoint p, bool vertical)
    {
        _cellGrid.Query(new GraphRect(p.X, p.Y, 0f, 0f), _scratch);
        foreach (int i in _scratch)
            if (Cells[i].Vertical == vertical && Contains(Cells[i].Rect, p))
                return i;
        return -1;
    }

    /// <summary>
    /// The cell of the run's own axis that holds the whole run: its cross coordinate strictly
    /// inside the cell and both ends inside along the axis, allowing the margin a merge may have
    /// trimmed. -1 when no cell does — the run touches an obstacle or straddles two cells.
    /// </summary>
    internal int CellOfRun(GraphPoint a, GraphPoint b)
    {
        bool vertical = MathF.Abs(a.X - b.X) < MathF.Abs(a.Y - b.Y);
        var box = new GraphRect(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Abs(a.X - b.X), MathF.Abs(a.Y - b.Y));
        _cellGrid.Query(box, _scratch);
        foreach (int i in _scratch)
        {
            if (Cells[i].Vertical != vertical)
                continue;
            var rect = Cells[i].Rect;
            bool inside = vertical
                ? a.X > rect.X && a.X < rect.Right && box.Y >= rect.Y - Margin && box.Bottom <= rect.Bottom + Margin
                : a.Y > rect.Y && a.Y < rect.Bottom && box.X >= rect.X - Margin && box.Right <= rect.Right + Margin;
            if (inside)
                return i;
        }

        return -1;
    }

    /// <summary>Whether the segment passes through any grown obstacle other than the two skipped ids.</summary>
    internal bool SegmentHitsObstacle(GraphPoint a, GraphPoint b, int skipA, int skipB)
    {
        var box = new GraphRect(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Abs(a.X - b.X), MathF.Abs(a.Y - b.Y));
        _obstacleGrid.Query(box, _scratch);
        foreach (int i in _scratch)
            if (i != skipA && i != skipB && LayoutMetricsCounter.SegmentHitsRect(a, b, Obstacles[i]))
                return true;
        return false;
    }

    /// <summary>Per cell, the cells of the other axis it overlaps by at least two margins both ways, ascending.</summary>
    internal IReadOnlyList<int>[] Adjacent { get; }

    private IReadOnlyList<int>[] BuildAdjacency()
    {
        var lists = new List<int>[Cells.Count];
        for (int i = 0; i < lists.Length; i++)
            lists[i] = [];

        float least = 2f * Margin;
        var hits = new List<int>();
        for (int v = 0; v < Cells.Count; v++)
        {
            if (!Cells[v].Vertical)
                continue;
            _cellGrid.Query(Cells[v].Rect, hits);
            foreach (int h in hits)
            {
                if (Cells[h].Vertical)
                    continue;
                var o = Overlap(v, h);
                if (o.Width >= least && o.Height >= least)
                {
                    lists[v].Add(h);
                    lists[h].Add(v);
                }
            }
        }

        var result = new IReadOnlyList<int>[Cells.Count];
        for (int i = 0; i < lists.Length; i++)
        {
            lists[i].Sort();
            result[i] = lists[i];
        }

        return result;
    }

    /// <summary>The intersection of two cells' rectangles; negative width or height when they do not overlap.</summary>
    internal GraphRect Overlap(int a, int b)
    {
        var p = Cells[a].Rect;
        var q = Cells[b].Rect;
        float x = MathF.Max(p.X, q.X);
        float y = MathF.Max(p.Y, q.Y);
        return new GraphRect(x, y, MathF.Min(p.Right, q.Right) - x, MathF.Min(p.Bottom, q.Bottom) - y);
    }

    internal static bool IsHorizontalSide(HandleSide side) => side is HandleSide.Left or HandleSide.Right;

    /// <summary>
    /// The cell a port's first run lies in: the cell of the run's axis containing the point half
    /// a margin beyond the port's own grown rectangle. -1 when another obstacle covers that point
    /// — the port is walled in.
    /// </summary>
    /// <summary>
    /// The cell a port's first run starts in, probed half a margin outside the port's own grown
    /// obstacle on the port's side — not outside the port itself, which on a shaped node may sit
    /// inside the box, where no cell exists. An obstacle of -1 probes from the port.
    /// </summary>
    internal int PortCell(GraphPoint port, HandleSide side, int obstacle = -1)
    {
        float reach = 1.5f * Margin;
        var probe = side switch
        {
            HandleSide.Left => new GraphPoint(port.X - reach, port.Y),
            HandleSide.Right => new GraphPoint(port.X + reach, port.Y),
            HandleSide.Top => new GraphPoint(port.X, port.Y - reach),
            _ => new GraphPoint(port.X, port.Y + reach),
        };
        if (obstacle >= 0 && obstacle < Obstacles.Count)
        {
            var box = Obstacles[obstacle];
            float half = 0.5f * Margin;
            probe = side switch
            {
                HandleSide.Left => new GraphPoint(MathF.Min(probe.X, box.X - half), port.Y),
                HandleSide.Right => new GraphPoint(MathF.Max(probe.X, box.Right + half), port.Y),
                HandleSide.Top => new GraphPoint(port.X, MathF.Min(probe.Y, box.Y - half)),
                _ => new GraphPoint(port.X, MathF.Max(probe.Y, box.Bottom + half)),
            };
        }

        return CellAt(probe, vertical: !IsHorizontalSide(side));
    }

    /// <summary>
    /// Whether a run at <paramref name="coordinate"/> along the cell's run axis lies inside it.
    /// The cell edge is already a margin from any card (the obstacles are grown), so a port on a
    /// card's own row turns into the cell that ends at that row.
    /// </summary>
    internal bool HoldsCoordinate(int cell, float coordinate)
    {
        var rect = Cells[cell].Rect;
        return Cells[cell].Vertical
            ? coordinate >= rect.Y && coordinate <= rect.Bottom
            : coordinate >= rect.X && coordinate <= rect.Right;
    }
}
