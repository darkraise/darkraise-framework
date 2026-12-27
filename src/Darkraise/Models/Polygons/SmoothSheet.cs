namespace Darkraise.Models.Polygons;

/// <summary>
/// Values on the points of a face graph (places, or one UV layer) that one Catmull-Clark level after the other refines.
/// The new points are the old ones first, then one for each edge, then one for each face.
/// </summary>
/// <param name="graph">The faces.</param>
/// <param name="values"><paramref name="width"/> numbers for each point.</param>
/// <param name="width">How many numbers a point has.</param>
/// <param name="straightBorders">Whether borders stay as they are; else they bend smoothly between their corners.</param>
internal sealed class SmoothSheet(FaceGraph graph, double[] values, int width, bool straightBorders)
{
    // The place of each corner within its face.
    private readonly int[] _places = Places(graph.Sizes, graph.Corners.Length);

    public FaceGraph Graph => graph;

    public double[] Values => values;

    /// <summary>The number of points one level on.</summary>
    public long RefinedPoints => (long)graph.PointCount + graph.EdgeEnds.Count + graph.Sizes.Length;

    /// <summary>
    /// One level on: a square for each corner. With <paramref name="onLimit"/> the points are moved to where endless levels
    /// would take them (the limit masks of Halstead, Kass and DeRose for the inside, of a cubic spline for a border).
    /// </summary>
    public SmoothSheet Refine(bool onLimit, CancellationToken cancellationToken)
    {
        int[] corners = graph.Corners;
        int[] sizes = graph.Sizes;
        int edges = graph.EdgeEnds.Count;
        int points = graph.PointCount;
        double[] facePoints = new double[sizes.Length * width];
        double[] edgePoints = new double[edges * width];
        int[] faceOf = new int[corners.Length];
        Walk(
            (corner, face, _, _) =>
            {
                faceOf[corner] = face;
                Add(facePoints, face, values, corners[corner], 1.0 / sizes[face]);
            },
            cancellationToken
        );

        // The middle of an edge, drawn halfway to the middle of the two faces beside it.
        Walk((corner, face, _, _) => Add(edgePoints, graph.Edge[corner], facePoints, face, 0.25), cancellationToken);
        for (int edge = 0; edge < edges; edge++)
        {
            (int a, int b) = graph.EdgeEnds[edge];
            bool border = graph.IsBorder(edge);
            if (border)
                Clear(edgePoints, edge);
            Add(edgePoints, edge, values, a, border ? 0.5 : 0.25);
            Add(edgePoints, edge, values, b, border ? 0.5 : 0.25);
        }

        PointKind[] kinds = Kinds(out int[] valence, out int[] facesAt);
        double[] oldPoints = OldPoints(kinds, valence, facesAt, facePoints, faceOf);
        double[] refined =
        [
            .. onLimit ? OldOnLimit(kinds, valence, oldPoints, edgePoints, facePoints, faceOf) : oldPoints,
            .. onLimit ? EdgesOnLimit(oldPoints, edgePoints, facePoints, faceOf, cancellationToken) : edgePoints,
            .. onLimit ? FacesOnLimit(oldPoints, edgePoints, facePoints, cancellationToken) : facePoints,
        ];
        cancellationToken.ThrowIfCancellationRequested();

        int[] newCorners = new int[corners.Length * 4];
        Walk(
            (corner, face, _, previous) =>
            {
                for (int i = 0; i < 4; i++)
                    newCorners[(corner * 4) + i] = Side(corner, face, i) switch
                    {
                        0 => corners[corner],
                        1 => points + graph.Edge[corner],
                        2 => points + edges + face,
                        _ => points + graph.Edge[previous],
                    };
            },
            cancellationToken
        );
        int[] squares = new int[corners.Length];
        Array.Fill(squares, 4);
        return new SmoothSheet(
            FaceGraph.Of(newCorners, squares, refined.Length / width, cancellationToken),
            refined,
            width,
            straightBorders
        );
    }

    /// <summary>
    /// Where corner <paramref name="i"/> of the new square at an old corner lies: 0 on that corner, 1 on the edge to the
    /// next, 2 in the middle of the face, 3 on the edge from the one before. The new squares of a square all start at the
    /// same side of it, so a texture's grain and the way they are cut into triangles run on across them.
    /// </summary>
    public int Side(int corner, int face, int i) => graph.Sizes[face] == 4 ? (i + 4 - _places[corner]) % 4 : i;

    private enum PointKind : byte
    {
        Inside,
        Border,
        Fixed,
    }

    private static int[] Places(int[] sizes, int corners)
    {
        int[] places = new int[corners];
        int corner = 0;
        foreach (int size in sizes)
            for (int i = 0; i < size; i++)
                places[corner++] = i;
        return places;
    }

    private PointKind[] Kinds(out int[] valence, out int[] facesAt)
    {
        valence = new int[graph.PointCount];
        facesAt = new int[graph.PointCount];
        int[] borders = new int[graph.PointCount];
        bool[] torn = new bool[graph.PointCount];
        for (int edge = 0; edge < graph.EdgeEnds.Count; edge++)
        {
            (int a, int b) = graph.EdgeEnds[edge];
            valence[a]++;
            valence[b]++;
            if (!graph.IsBorder(edge))
                continue;
            borders[a]++;
            borders[b]++;
            torn[a] |= graph.IsTorn(edge);
            torn[b] |= graph.IsTorn(edge);
        }

        foreach (int point in graph.Corners)
            facesAt[point]++;
        var kinds = new PointKind[graph.PointCount];
        for (int i = 0; i < kinds.Length; i++)
        {
            // The corner of a sheet belongs to one face alone and stays; so does a point where borders cross or end.
            bool bends = borders[i] == 2 && facesAt[i] > 1 && !torn[i] && !straightBorders;
            kinds[i] =
                valence[i] == 0 ? PointKind.Fixed
                : borders[i] == 0 ? PointKind.Inside
                : bends ? PointKind.Border
                : PointKind.Fixed;
        }

        return kinds;
    }

    private double[] OldPoints(PointKind[] kinds, int[] valence, int[] facesAt, double[] facePoints, int[] faceOf)
    {
        double[] moved = new double[values.Length];
        for (int i = 0; i < kinds.Length; i++)
        {
            // Inside: (F + 2R + (n - 3)P) / n, with R the mean of the edges' middles.
            double n = valence[i];
            Add(
                moved,
                i,
                values,
                i,
                kinds[i] switch
                {
                    PointKind.Fixed => 1,
                    PointKind.Border => 0.75,
                    _ => (n - 3 + 1) / n,
                }
            );
        }

        for (int edge = 0; edge < graph.EdgeEnds.Count; edge++)
        {
            (int a, int b) = graph.EdgeEnds[edge];
            Pull(a, b);
            Pull(b, a);

            void Pull(int at, int other)
            {
                if (kinds[at] == PointKind.Inside)
                    Add(moved, at, values, other, 1.0 / ((double)valence[at] * valence[at]));
                else if (kinds[at] == PointKind.Border && graph.IsBorder(edge))
                    Add(moved, at, values, other, 0.125);
            }
        }

        for (int corner = 0; corner < faceOf.Length; corner++)
        {
            int point = graph.Corners[corner];
            if (kinds[point] == PointKind.Inside)
                Add(moved, point, facePoints, faceOf[corner], 1.0 / ((double)valence[point] * facesAt[point]));
        }

        return moved;
    }

    private double[] OldOnLimit(
        PointKind[] kinds,
        int[] valence,
        double[] oldPoints,
        double[] edgePoints,
        double[] facePoints,
        int[] faceOf
    )
    {
        double[] limit = new double[oldPoints.Length];
        for (int i = 0; i < kinds.Length; i++)
        {
            double n = valence[i];
            Add(
                limit,
                i,
                oldPoints,
                i,
                kinds[i] switch
                {
                    PointKind.Fixed => 1,
                    PointKind.Border => 4.0 / 6,
                    _ => n / (n + 5),
                }
            );
        }

        for (int edge = 0; edge < graph.EdgeEnds.Count; edge++)
        {
            (int a, int b) = graph.EdgeEnds[edge];
            Pull(a);
            Pull(b);

            void Pull(int at)
            {
                double n = valence[at];
                if (kinds[at] == PointKind.Inside)
                    Add(limit, at, edgePoints, edge, 4 / (n * (n + 5)));
                else if (kinds[at] == PointKind.Border && graph.IsBorder(edge))
                    Add(limit, at, edgePoints, edge, 1.0 / 6);
            }
        }

        for (int corner = 0; corner < faceOf.Length; corner++)
        {
            int point = graph.Corners[corner];
            double n = valence[point];
            if (kinds[point] == PointKind.Inside)
                Add(limit, point, facePoints, faceOf[corner], 1 / (n * (n + 5)));
        }

        return limit;
    }

    private double[] EdgesOnLimit(
        double[] oldPoints,
        double[] edgePoints,
        double[] facePoints,
        int[] faceOf,
        CancellationToken cancellationToken
    )
    {
        double[] limit = new double[edgePoints.Length];
        for (int edge = 0; edge < graph.EdgeEnds.Count; edge++)
        {
            bool border = graph.IsBorder(edge);
            (int a, int b) = graph.EdgeEnds[edge];
            Add(
                limit,
                edge,
                edgePoints,
                edge,
                !border ? 16.0 / 36
                    : straightBorders ? 1
                    : 4.0 / 6
            );
            if (border && straightBorders)
                continue;
            Add(limit, edge, oldPoints, a, border ? 1.0 / 6 : 4.0 / 36);
            Add(limit, edge, oldPoints, b, border ? 1.0 / 6 : 4.0 / 36);
        }

        Walk(
            (corner, _, next, previous) =>
            {
                int edge = graph.Edge[corner];
                if (graph.IsBorder(edge))
                    return;
                Add(limit, edge, facePoints, faceOf[corner], 4.0 / 36);
                Add(limit, edge, edgePoints, graph.Edge[next], 1.0 / 36);
                Add(limit, edge, edgePoints, graph.Edge[previous], 1.0 / 36);
            },
            cancellationToken
        );
        return limit;
    }

    private double[] FacesOnLimit(
        double[] oldPoints,
        double[] edgePoints,
        double[] facePoints,
        CancellationToken cancellationToken
    )
    {
        double[] limit = new double[facePoints.Length];
        for (int face = 0; face < graph.Sizes.Length; face++)
            Add(limit, face, facePoints, face, graph.Sizes[face] / (graph.Sizes[face] + 5.0));
        Walk(
            (corner, face, _, _) =>
            {
                double n = graph.Sizes[face];
                Add(limit, face, edgePoints, graph.Edge[corner], 4 / (n * (n + 5)));
                Add(limit, face, oldPoints, graph.Corners[corner], 1 / (n * (n + 5)));
            },
            cancellationToken
        );
        return limit;
    }

    /// <summary>Calls <paramref name="visit"/> for each corner with its face, the next corner and the one before.</summary>
    private void Walk(Action<int, int, int, int> visit, CancellationToken cancellationToken)
    {
        int first = 0;
        for (int face = 0; face < graph.Sizes.Length; first += graph.Sizes[face++])
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            int size = graph.Sizes[face];
            for (int i = 0; i < size; i++)
                visit(first + i, face, first + ((i + 1) % size), first + ((i + size - 1) % size));
        }
    }

    private void Add(double[] to, int at, double[] from, int source, double share)
    {
        for (int i = 0; i < width; i++)
            to[(at * width) + i] += from[(source * width) + i] * share;
    }

    private void Clear(double[] of, int at) => Array.Clear(of, at * width, width);
}
