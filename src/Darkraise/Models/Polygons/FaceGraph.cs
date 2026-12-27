namespace Darkraise.Models.Polygons;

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
}
