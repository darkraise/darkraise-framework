namespace Darkraise.Models.Polygons;

/// <summary>What Catmull-Clark subdivision does with a point.</summary>
internal enum PointKind : byte
{
    /// <summary>Faces lie all round it.</summary>
    Inside,

    /// <summary>It slides along the two border edges it lies on.</summary>
    Border,

    /// <summary>It stays where it is.</summary>
    Fixed,
}

/// <summary>
/// Which edges the faces of a mesh, or of one of its UV layers, share. Edges are numbered as the faces are walked, for each
/// face the edge that closes it first.
/// </summary>
internal sealed class FaceGraph
{
    // How often an edge is walked from its lower point to its higher one, and back.
    private readonly int[] _up;
    private readonly int[] _down;

    private FaceGraph(int[] corners, int[] sizes, int pointCount, List<(int A, int B)> edges)
    {
        Corners = corners;
        Sizes = sizes;
        PointCount = pointCount;
        EdgeEnds = edges;
        Edge = new int[corners.Length];
        _up = new int[edges.Count];
        _down = new int[edges.Count];
    }

    /// <summary>The point of each corner, face after face.</summary>
    public int[] Corners { get; }

    /// <summary>How many corners each face has.</summary>
    public int[] Sizes { get; }

    public int PointCount { get; }

    /// <summary>The two points of each edge.</summary>
    public IReadOnlyList<(int A, int B)> EdgeEnds { get; }

    /// <summary>For each corner, the edge to the next corner of its face.</summary>
    public int[] Edge { get; }

    /// <summary>Whether two faces that lie the same way round do not share this edge: a rim, or a <see cref="IsTorn"/> edge.</summary>
    public bool IsBorder(int edge) => _up[edge] != 1 || _down[edge] != 1;

    /// <summary>
    /// Whether an edge has faces that make no surface together: three or more, or two of which one is turned over.
    /// </summary>
    public bool IsTorn(int edge) => IsBorder(edge) && _up[edge] + _down[edge] > 1;

    public static FaceGraph Of(int[] corners, int[] sizes, int pointCount, CancellationToken cancellationToken)
    {
        var known = new Dictionary<(int, int), int>(corners.Length);
        var ends = new List<(int A, int B)>(corners.Length);
        int[] edgeOf = new int[corners.Length];
        int first = 0;
        for (int face = 0; face < sizes.Length; first += sizes[face++])
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            int size = sizes[face];
            for (int i = 0; i < size; i++)
            {
                int corner = first + ((i + size - 1) % size);
                int a = corners[corner];
                int b = corners[first + i];
                (int, int) key = a < b ? (a, b) : (b, a);
                if (!known.TryGetValue(key, out int edge))
                {
                    edge = ends.Count;
                    known.Add(key, edge);
                    ends.Add(key);
                }

                edgeOf[corner] = edge;
            }
        }

        var graph = new FaceGraph(corners, sizes, pointCount, ends);
        edgeOf.CopyTo(graph.Edge, 0);
        first = 0;
        foreach (int size in sizes)
        {
            for (int i = 0; i < size; i++)
            {
                bool up = corners[first + i] < corners[first + ((i + 1) % size)];
                (up ? graph._up : graph._down)[edgeOf[first + i]]++;
            }

            first += size;
        }

        return graph;
    }

    /// <summary>What subdivision does with each point.</summary>
    /// <param name="straightBorders">Whether borders stay as they are; else they bend smoothly between their corners.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public PointKind[] Kinds(bool straightBorders, CancellationToken cancellationToken)
    {
        int[] fans = Fans(cancellationToken);
        int[] fansAt = new int[PointCount];
        int[] facesAt = new int[PointCount];
        for (int corner = 0; corner < Corners.Length; corner++)
        {
            facesAt[Corners[corner]]++;
            if (fans[corner] == corner)
                fansAt[Corners[corner]]++;
        }

        cancellationToken.ThrowIfCancellationRequested();
        int[] rims = new int[PointCount];
        int[] torn = new int[PointCount];
        for (int edge = 0; edge < EdgeEnds.Count; edge++)
        {
            if (!IsBorder(edge))
                continue;
            int[] of = IsTorn(edge) ? torn : rims;
            of[EdgeEnds[edge].A]++;
            of[EdgeEnds[edge].B]++;
        }

        // A fan between two torn edges ends once on each: the sum of its ends is then the sum of the two.
        long[] sums = new long[Corners.Length];
        long[] both = new long[PointCount];
        bool[] turnsBack = new bool[PointCount];
        int first = 0;
        foreach (int size in Sizes)
        {
            for (int i = 0; i < size; i++)
            {
                int edge = Edge[first + i];
                if (!IsBorder(edge))
                    continue;
                End(first + i, edge);
                End(first + ((i + 1) % size), edge);
            }

            first += size;
        }

        for (int edge = 0; edge < EdgeEnds.Count; edge++)
        {
            if (!IsTorn(edge))
                continue;
            both[EdgeEnds[edge].A] += edge + 1L;
            both[EdgeEnds[edge].B] += edge + 1L;
        }

        for (int corner = 0; corner < Corners.Length; corner++)
        {
            if (fans[corner] == corner)
                turnsBack[Corners[corner]] |= sums[corner] != both[Corners[corner]];
        }

        var kinds = new PointKind[PointCount];
        for (int i = 0; i < kinds.Length; i++)
        {
            // Where separate fans of faces meet in a point, it is held; and the corner of a sheet, which has one face alone.
            // A line that three or more sheets share bends like a rim, one between two turned against each other does not.
            bool bends = (rims[i], torn[i]) switch
            {
                (2, 0) => fansAt[i] == 1 && facesAt[i] > 1,
                (0, 2) => fansAt[i] > 2 && !turnsBack[i],
                _ => false,
            };
            kinds[i] =
                rims[i] + torn[i] == 0 && fansAt[i] == 1 ? PointKind.Inside
                : bends && !straightBorders ? PointKind.Border
                : PointKind.Fixed;
        }

        return kinds;

        void End(int corner, int edge) => sums[fans[corner]] += edge + 1L;
    }

    /// <summary>
    /// For each corner the first of its fan: the faces at its point that hang together over edges of two faces.
    /// </summary>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <param name="parted">Edges that end a fan although two faces share them, or null for none.</param>
    public int[] Fans(CancellationToken cancellationToken, bool[]? parted = null)
    {
        int[] fans = new int[Corners.Length];
        for (int corner = 0; corner < fans.Length; corner++)
            fans[corner] = corner;
        var seen = new (int Corner, int Next)[EdgeEnds.Count];
        Array.Fill(seen, (-1, -1));
        int first = 0;
        for (int face = 0; face < Sizes.Length; first += Sizes[face++])
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            for (int i = 0; i < Sizes[face]; i++)
            {
                int corner = first + i;
                int next = first + ((i + 1) % Sizes[face]);
                int edge = Edge[corner];
                if (IsBorder(edge) || (parted is not null && parted[edge]))
                    continue;
                if (seen[edge].Corner < 0)
                {
                    seen[edge] = (corner, next);
                    continue;
                }

                // The other face walks the edge the other way.
                Join(corner, seen[edge].Next);
                Join(next, seen[edge].Corner);
            }
        }

        for (int corner = 0; corner < fans.Length; corner++)
            fans[corner] = Find(corner);
        return fans;

        int Find(int corner)
        {
            while (fans[corner] != corner)
                corner = fans[corner] = fans[fans[corner]];
            return corner;
        }

        void Join(int a, int b)
        {
            (a, b) = (Find(a), Find(b));
            fans[Math.Max(a, b)] = Math.Min(a, b);
        }
    }
}
