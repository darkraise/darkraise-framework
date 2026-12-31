namespace Darkraise.Models.Polygons;

/// <summary>
/// Values on the points of a face graph (places, or one UV layer) that one Catmull-Clark level after the other refines.
/// The new points are the old ones first, then one for each edge, then one for each face.
/// </summary>
/// <param name="graph">The faces.</param>
/// <param name="values"><paramref name="width"/> numbers for each point.</param>
/// <param name="width">How many numbers a point has.</param>
/// <param name="straightBorders">Whether borders stay as they are; else they bend smoothly between their corners.</param>
/// <param name="kinds">What becomes of each point: <see cref="FaceGraph.Kinds"/> of the first level, handed on by each.</param>
/// <param name="sharp">The sharpness of each edge as <see cref="Creases"/> has it, or null when none is a crease.</param>
internal sealed class SmoothSheet(
    FaceGraph graph,
    double[] values,
    int width,
    bool straightBorders,
    PointKind[] kinds,
    double[]? sharp = null
)
{
    // The place of each corner within its face.
    private readonly int[] _places = Places(graph.Sizes, graph.Corners.Length);

    public FaceGraph Graph => graph;

    public double[] Values => values;

    public PointKind[] Kinds => kinds;

    /// <summary>The sheet of the first level.</summary>
    public static SmoothSheet Of(
        FaceGraph graph,
        double[] values,
        int width,
        bool straightBorders,
        CancellationToken cancellationToken
    ) => new(graph, values, width, straightBorders, graph.Kinds(straightBorders, cancellationToken));

    /// <summary>The same sheet with creases.</summary>
    /// <param name="sharpness">The sharpness of each edge.</param>
    public SmoothSheet With(double[] sharpness) => new(graph, values, width, straightBorders, kinds, sharpness);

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
            if (sharp is not null && !border && sharp[edge] > 0)
            {
                double share = Math.Min(1, sharp[edge]);
                for (int i = edge * width; i < (edge + 1) * width; i++)
                    edgePoints[i] *= 1 - share;
                Add(edgePoints, edge, values, a, share / 2);
                Add(edgePoints, edge, values, b, share / 2);
            }
        }

        (int[] valence, int[] facesAt) = Count();
        double[] oldPoints = OldPoints(valence, facesAt, facePoints, faceOf);
        if (sharp is not null)
            Crease(oldPoints, valence, facesAt, facePoints, faceOf);
        double[] refined =
        [
            .. onLimit ? OldOnLimit(valence, oldPoints, edgePoints, facePoints, faceOf) : oldPoints,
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
        var finer = FaceGraph.Of(newCorners, squares, refined.Length / width, cancellationToken);
        return new SmoothSheet(
            finer,
            refined,
            width,
            straightBorders,
            [
                .. kinds,
                .. Enumerable
                    .Range(0, edges)
                    .Select(edge =>
                        !graph.IsBorder(edge) ? PointKind.Inside
                        : straightBorders ? PointKind.Fixed
                        : PointKind.Border
                    ),
                .. Enumerable.Repeat(PointKind.Inside, sizes.Length),
            ],
            sharp is null ? null : Halves(finer, points, points + edges)
        );
    }

    /// <summary>The values where endless levels would take them, for a sheet with creases whose faces are all squares.</summary>
    /// <param name="level">How many levels it is from the first.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public double[] OnLimit(int level, CancellationToken cancellationToken)
    {
        double[] limit = [.. values];
        (int[] firstEdge, int[] edgesAt) = Gathered(graph.EdgeEnds.SelectMany(ends => new[] { ends.A, ends.B }));
        (int[] firstCorner, int[] cornersAt) = Gathered(graph.Corners);
        var ring = new CreaseRing(width);
        int[] number = new int[graph.EdgeEnds.Count];
        for (int point = 0; point < kinds.Length; point++)
        {
            if ((point & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (kinds[point] == PointKind.Fixed)
                continue;
            Span<int> spokes = edgesAt.AsSpan(firstEdge[point]..firstEdge[point + 1]);
            Span<int> corners = cornersAt.AsSpan(firstCorner[point]..firstCorner[point + 1]);
            ring.Begin(At(point), spokes.Length, corners.Length);
            for (int i = 0; i < spokes.Length; i++)
            {
                int edge = spokes[i] / 2;
                (int a, int b) = graph.EdgeEnds[edge];
                number[edge] = i;
                ring.AddSpoke(At(a == point ? b : a), sharp?[edge] ?? 0, graph.IsBorder(edge));
            }

            foreach (int corner in corners)
            {
                int square = corner & ~3;
                ring.AddFace(
                    number[graph.Edge[corner]],
                    number[graph.Edge[square + ((corner + 3) & 3)]],
                    At(graph.Corners[square + ((corner + 2) & 3)])
                );
            }

            Creases.OnLimit(ring, level, limit.AsSpan(point * width, width));
        }

        return limit;
    }

    private ReadOnlySpan<double> At(int point) => values.AsSpan(point * width, width);

    /// <summary>For each point where its entries begin, and the places of all entries, point after point.</summary>
    private (int[] First, int[] Places) Gathered(IEnumerable<int> pointOf)
    {
        int[] of = [.. pointOf];
        int[] first = new int[kinds.Length + 1];
        foreach (int point in of)
            first[point + 1]++;
        for (int point = 0; point < kinds.Length; point++)
            first[point + 1] += first[point];
        int[] next = [.. first];
        int[] places = new int[of.Length];
        for (int i = 0; i < of.Length; i++)
            places[next[of[i]]++] = i;
        return (first, places);
    }

    /// <summary>The sharpness of the edges one level on: each half has what is left of its edge's.</summary>
    /// <param name="finer">The faces one level on.</param>
    /// <param name="middles">The point in the middle of the first edge; those of the others follow.</param>
    /// <param name="end">The number after the last of them.</param>
    private double[] Halves(FaceGraph finer, int middles, int end)
    {
        double[] left = new double[finer.EdgeEnds.Count];
        for (int edge = 0; edge < left.Length; edge++)
        {
            (int a, int b) = finer.EdgeEnds[edge];
            if (a < middles && b >= middles && b < end)
                left[edge] = Creases.After(sharp![b - middles]);
        }

        return left;
    }

    /// <summary>Moves the points at which creases meet as these ask for it.</summary>
    private void Crease(double[] moved, int[] valence, int[] facesAt, double[] facePoints, int[] faceOf)
    {
        bool[] creased = new bool[kinds.Length];
        for (int edge = 0; edge < sharp!.Length; edge++)
        {
            if (graph.IsBorder(edge) || !(sharp[edge] > 0))
                continue;
            (int a, int b) = graph.EdgeEnds[edge];
            creased[a] = creased[b] = true;
        }

        (int[] first, int[] edgesAt) = Gathered(graph.EdgeEnds.SelectMany(ends => new[] { ends.A, ends.B }));
        double[] spokes = new double[valence.Max()];
        var rules = new CreaseRule[kinds.Length];
        for (int point = 0; point < kinds.Length; point++)
        {
            creased[point] &= kinds[point] != PointKind.Fixed;
            if (!creased[point])
                continue;
            for (int i = 0; i < valence[point]; i++)
                spokes[i] = Sharpness(edgesAt[first[point] + i] / 2);
            CreaseRule rule = rules[point] = Creases.RuleOf(spokes.AsSpan(0, valence[point]));
            double n = valence[point];
            Clear(moved, point);
            Add(moved, point, values, point, (rule.Smooth * (n - 2) / n) + (rule.Along * 0.75) + rule.Stays);
            for (int i = 0; i < valence[point]; i++)
            {
                (int a, int b) = graph.EdgeEnds[edgesAt[first[point] + i] / 2];
                double share = (rule.Smooth / (n * n)) + (spokes[i] > rule.Over ? rule.Along / 8 : 0);
                Add(moved, point, values, a == point ? b : a, share);
            }
        }

        for (int corner = 0; corner < faceOf.Length; corner++)
        {
            int point = graph.Corners[corner];
            if (creased[point])
                Add(moved, point, facePoints, faceOf[corner], rules[point].Smooth / ((double)valence[point] * facesAt[point]));
        }

        double Sharpness(int edge) => graph.IsBorder(edge) ? Creases.Endless : sharp[edge];
    }

    /// <summary>
    /// Where corner <paramref name="i"/> of the new square at an old corner lies: 0 on that corner, 1 on the edge to the
    /// next, 2 in the middle of the face, 3 on the edge from the one before. The new squares of a square all start at the
    /// same side of it, so a texture's grain and the way they are cut into triangles run on across them.
    /// </summary>
    public int Side(int corner, int face, int i) => graph.Sizes[face] == 4 ? (i + 4 - _places[corner]) % 4 : i;

    private static int[] Places(int[] sizes, int corners)
    {
        int[] places = new int[corners];
        int corner = 0;
        foreach (int size in sizes)
            for (int i = 0; i < size; i++)
                places[corner++] = i;
        return places;
    }

    /// <summary>The number of edges and of faces at each point.</summary>
    private (int[] Valence, int[] FacesAt) Count()
    {
        int[] valence = new int[graph.PointCount];
        int[] facesAt = new int[graph.PointCount];
        foreach ((int a, int b) in graph.EdgeEnds)
        {
            valence[a]++;
            valence[b]++;
        }

        foreach (int point in graph.Corners)
            facesAt[point]++;
        return (valence, facesAt);
    }

    private double[] OldPoints(int[] valence, int[] facesAt, double[] facePoints, int[] faceOf)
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

    private double[] OldOnLimit(int[] valence, double[] oldPoints, double[] edgePoints, double[] facePoints, int[] faceOf)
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
