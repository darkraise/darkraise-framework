using System.Collections.Immutable;
using System.Numerics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections;

// doc 04 §Marching-ants pipeline (FR-SEL-06). Marching squares at the 50%-coverage threshold
// (v >= 128) over the selection mask, clipped to the viewport inflated by a margin, emitting
// document-space polylines. Each sample stands for the pixel block it was read from, so a cell's
// corners sit at block centres and the contour crosses each cell edge on the block boundary
// (doc 04 prescribes no value interpolation). A contour that turns inside a cell runs through the
// cell's centre, a block corner, instead of cutting across it: the outline follows pixel edges, so
// a rectangle keeps square corners and nothing sits half a pixel off the selection when zoomed in.
// Every vertex lands on the block grid and the result is bit-for-bit deterministic. Cross-tile and cross-cell stitching is
// implicit: a crossing point is keyed by the integer grid-edge it lies on, so the two cells that
// share that edge resolve to the same node regardless of tile boundaries. Uniform tiles are never
// leased for pixels (their coverage is read via TryGetUniform) so a large flat selection touches no
// buffer pool.
public static class SelectionOutlineExtractor
{
    private const int VertexBudget = 100_000; // doc 04 §Vertex budget
    private const int MaxLevel = 5; // 2^5 = 32x subsampling; deeper is never needed at screen scale
    private const int ClipMargin = 64; // ants extend past the viewport so a pan does not pop them (doc 04)

    // level = 2^level subsampling of the mask. Coordinates are emitted in document space
    // (level coordinates x 2^level). Over-budget extractions re-run one level coarser and flag the
    // returned (coarser) result IsTruncated.
    public static SelectionOutline Extract(DocumentRevision revision, RectI viewportDocRect, int level)
    {
        var active = revision.Selection.Active;
        if (!active.IsActive)
            return new SelectionOutline(0, ImmutableArray<SelectionPolyline>.Empty, false);

        var clip = RectI.Intersect(active.Bounds, Inflate(viewportDocRect, ClipMargin));
        var nodes = new List<Vector2>();
        var edges = new List<(int U, int V)>();
        var ids = new Dictionary<long, int>();
        // The budget is counted on the raw crossing points, so a pass over it is given up before the trace and
        // before the rest of the mask is walked. The deepest level has no budget.
        bool truncated = false;
        while (!RunCellPass(active.Mask, clip, level, level < MaxLevel ? VertexBudget : int.MaxValue, nodes, edges, ids))
        {
            truncated = true;
            level++;
        }
        return new SelectionOutline(active.Version, TraceAndMerge(nodes, edges), truncated);
    }

    // Segment table for the 16 marching-squares cases. Corner bits: TL=1, TR=2, BR=4, BL=8.
    // Each entry is a flat list of edge pairs; edge ids are T=0, R=1, B=2, L=3. Cases 5 and 10 are
    // saddles resolved by separating the two set corners (a fixed, deterministic choice).
    private static readonly int[]?[] CaseSegments =
    [
        null, // 0
        [3, 0], // 1  TL         L-T
        [0, 1], // 2  TR         T-R
        [3, 1], // 3  TL TR      L-R
        [1, 2], // 4  BR         R-B
        [3, 0, 1, 2], // 5  TL BR      L-T, R-B (saddle)
        [0, 2], // 6  TR BR      T-B
        [3, 2], // 7  TL TR BR   L-B
        [3, 2], // 8  BL         L-B
        [0, 2], // 9  TL BL      T-B
        [0, 1, 3, 2], // 10 TR BL      T-R, L-B (saddle)
        [1, 2], // 11 TL TR BL   R-B
        [3, 1], // 12 BR BL      L-R
        [0, 1], // 13 TL BR BL   T-R
        [3, 0], // 14 TR BR BL   L-T
        null, // 15
    ];

    // False when more points than the budget came up; the lists are then of no use.
    private static bool RunCellPass(
        MaskSurface mask,
        RectI clip,
        int level,
        int budget,
        List<Vector2> nodes,
        List<(int, int)> edges,
        Dictionary<long, int> map
    )
    {
        nodes.Clear();
        edges.Clear();
        map.Clear();
        if (clip.IsEmpty)
            return true;

        int scale = 1 << level;
        float half = scale * 0.5f;

        // Cell corners are sampled at level-grid positions (sample s -> document pixel s*scale). A
        // one-cell margin on every side lets a contour that runs along the canvas edge close, and
        // makes a contour that runs off the clip terminate just past the boundary as an open path.
        int firstX = clip.X >> level,
            lastX = (clip.Right - 1) >> level;
        int firstY = clip.Y >> level,
            lastY = (clip.Bottom - 1) >> level;
        int cLoX = firstX - 1,
            cHiX = lastX + 1;
        int cLoY = firstY - 1,
            cHiY = lastY + 1;
        int baseCol = cLoX,
            baseRow = cLoY;

        using var sampler = new MaskSampler(mask);

        for (int cy = cLoY; cy <= cHiY; cy++)
        {
            if (nodes.Count > budget)
                return false;
            int yT = cy << level;
            int yB = (cy + 1) << level;
            for (int cx = cLoX; cx <= cHiX; cx++)
            {
                int xL = cx << level;
                int xR = (cx + 1) << level;
                bool tl = sampler.Inside(xL, yT);
                bool tr = sampler.Inside(xR, yT);
                bool bl = sampler.Inside(xL, yB);
                bool br = sampler.Inside(xR, yB);
                int code = (tl ? 1 : 0) | (tr ? 2 : 0) | (br ? 4 : 0) | (bl ? 8 : 0);
                var segs = CaseSegments[code];
                if (segs is null)
                    continue;
                for (int s = 0; s < segs.Length; s += 2)
                {
                    int u = EdgeNode(segs[s], cx, cy, scale, half, baseCol, baseRow, map, nodes);
                    int v = EdgeNode(segs[s + 1], cx, cy, scale, half, baseCol, baseRow, map, nodes);
                    if (IsHorizontalEdge(segs[s]) == IsHorizontalEdge(segs[s + 1]))
                    {
                        edges.Add((u, v));
                        continue;
                    }
                    // Never keyed: a saddle's two turns both pass the centre, and sharing one node there
                    // would give it degree 4, which the trace cannot walk.
                    int corner = nodes.Count;
                    nodes.Add(new Vector2((cx + 1) * scale, (cy + 1) * scale));
                    edges.Add((u, corner));
                    edges.Add((corner, v));
                }
            }
        }
        return nodes.Count <= budget;
    }

    private static int EdgeNode(
        int edge,
        int cx,
        int cy,
        int scale,
        float half,
        int baseCol,
        int baseRow,
        Dictionary<long, int> map,
        List<Vector2> nodes
    ) =>
        edge switch
        {
            0 => Node(cx, cy, 0, (cx + 1) * scale, (cy * scale) + half, baseCol, baseRow, map, nodes), // T
            1 => Node(cx + 1, cy, 1, ((cx + 1) * scale) + half, (cy + 1) * scale, baseCol, baseRow, map, nodes), // R
            2 => Node(cx, cy + 1, 0, (cx + 1) * scale, ((cy + 1) * scale) + half, baseCol, baseRow, map, nodes), // B
            _ => Node(cx, cy, 1, (cx * scale) + half, (cy + 1) * scale, baseCol, baseRow, map, nodes), // L
        };

    private static bool IsHorizontalEdge(int edge) => edge is 0 or 2;

    // A crossing point is identified by the integer grid edge it lies on (column, row, orientation),
    // rebased to the clip origin so the packed key stays small. Keying on grid-edge identity — never
    // on the float coordinate — makes stitching collision-free: the two cells sharing an edge hash to
    // the same node.
    private static int Node(
        int col,
        int row,
        int orient,
        float px,
        float py,
        int baseCol,
        int baseRow,
        Dictionary<long, int> map,
        List<Vector2> nodes
    )
    {
        long key = ((long)(col - baseCol) << 22) | ((long)(row - baseRow) << 1) | (uint)orient;
        if (map.TryGetValue(key, out int id))
            return id;
        id = nodes.Count;
        nodes.Add(new Vector2(px, py));
        map[key] = id;
        return id;
    }

    // Every crossing point has degree 1 or 2 (a grid edge is shared by at most two cells, each
    // contributing one incidence), so the segment set is a disjoint union of simple paths and cycles.
    // Degree-1 endpoints are contours cut by the clip/canvas boundary -> open polylines; the rest are
    // cycles -> closed polylines.
    private static ImmutableArray<SelectionPolyline> TraceAndMerge(List<Vector2> nodes, List<(int U, int V)> edges)
    {
        int nc = nodes.Count;
        if (nc == 0)
            return ImmutableArray<SelectionPolyline>.Empty;

        var adjA = new int[nc];
        var adjB = new int[nc];
        Array.Fill(adjA, -1);
        Array.Fill(adjB, -1);
        foreach (var (u, v) in edges)
        {
            if (adjA[u] == -1)
                adjA[u] = v;
            else if (adjB[u] == -1)
                adjB[u] = v;
            if (adjA[v] == -1)
                adjA[v] = u;
            else if (adjB[v] == -1)
                adjB[v] = u;
        }

        var visited = new bool[nc];
        var result = ImmutableArray.CreateBuilder<SelectionPolyline>();
        var buffer = new List<Vector2>();

        for (int i = 0; i < nc; i++)
        {
            if (visited[i])
                continue;
            int deg = (adjA[i] != -1 ? 1 : 0) + (adjB[i] != -1 ? 1 : 0);
            if (deg != 1)
                continue;
            buffer.Clear();
            Walk(i, nodes, adjA, adjB, visited, buffer);
            result.Add(new SelectionPolyline(MergeCollinear(buffer, closed: false), false));
        }

        for (int i = 0; i < nc; i++)
        {
            if (visited[i])
                continue;
            buffer.Clear();
            Walk(i, nodes, adjA, adjB, visited, buffer);
            result.Add(new SelectionPolyline(MergeCollinear(buffer, closed: true), true));
        }

        return result.ToImmutable();
    }

    private static void Walk(int start, List<Vector2> nodes, int[] adjA, int[] adjB, bool[] visited, List<Vector2> outBuffer)
    {
        int prev = -1,
            cur = start;
        while (cur != -1 && !visited[cur])
        {
            visited[cur] = true;
            outBuffer.Add(nodes[cur]);
            int a = adjA[cur],
                b = adjB[cur];
            int next =
                a != -1 && a != prev ? a
                : b != -1 && b != prev ? b
                : -1;
            prev = cur;
            cur = next;
        }
    }

    private static ReadOnlyMemory<Vector2> MergeCollinear(List<Vector2> pts, bool closed)
    {
        int n = pts.Count;
        if (n <= 2)
            return pts.ToArray();
        var outp = new List<Vector2>(n);
        for (int i = 0; i < n; i++)
        {
            if (!closed && (i == 0 || i == n - 1))
            {
                outp.Add(pts[i]);
                continue;
            }
            var prev = pts[((i - 1) + n) % n];
            var next = pts[(i + 1) % n];
            if (!Collinear(prev, pts[i], next))
                outp.Add(pts[i]);
        }
        return outp.ToArray();
    }

    // Exact collinearity on the half-integer grid: doubling makes every coordinate an integer, so the
    // cross product is computed in long arithmetic with no floating-point ambiguity.
    private static bool Collinear(Vector2 a, Vector2 b, Vector2 c)
    {
        long ax = (long)MathF.Round(a.X * 2f),
            ay = (long)MathF.Round(a.Y * 2f);
        long bx = (long)MathF.Round(b.X * 2f),
            by = (long)MathF.Round(b.Y * 2f);
        long cx = (long)MathF.Round(c.X * 2f),
            cy = (long)MathF.Round(c.Y * 2f);
        return (((bx - ax) * (cy - by)) - ((by - ay) * (cx - bx))) == 0;
    }

    private static RectI Inflate(RectI r, int margin) =>
        new(r.X - margin, r.Y - margin, r.Width + (2 * margin), r.Height + (2 * margin));

    // Caches one lease (or the uniform coverage) per tile for the life of a single pass; uniform
    // tiles are classified via TryGetUniform and never leased, so a flat selection reads no pixels.
    private sealed class MaskSampler : IDisposable
    {
        private readonly TileSurface _surface;
        private readonly int _w;
        private readonly int _h;
        private readonly Dictionary<TileIndex, Entry> _tiles = new();
        private readonly List<TileReadLease> _leases = new();

        public MaskSampler(MaskSurface mask)
        {
            _surface = mask.Surface;
            _w = mask.Size.Width;
            _h = mask.Size.Height;
        }

        public bool Inside(int px, int py)
        {
            if ((uint)px >= (uint)_w || (uint)py >= (uint)_h)
                return false; // outside the canvas reads as unselected, so contours close at the edge
            var tile = new TileIndex(px >> 8, py >> 8);
            if (!_tiles.TryGetValue(tile, out var e))
            {
                if (_surface.TryGetUniform(tile, out ulong v))
                    e = new Entry(true, (byte)v >= 128, null);
                else
                {
                    var lease = _surface.ReadTile(tile);
                    _leases.Add(lease);
                    e = new Entry(false, false, lease);
                }
                _tiles[tile] = e;
            }
            return e.Uniform ? e.UniformInside : e.Lease!.Pixels[((py & 255) << 8) | (px & 255)] >= 128;
        }

        public void Dispose()
        {
            foreach (var lease in _leases)
                lease.Dispose();
        }

        private readonly struct Entry(bool uniform, bool uniformInside, TileReadLease? lease)
        {
            public bool Uniform { get; } = uniform;
            public bool UniformInside { get; } = uniformInside;
            public TileReadLease? Lease { get; } = lease;
        }
    }
}
