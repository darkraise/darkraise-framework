using System.Numerics;

namespace Darkraise.Models.Polygons;

/// <summary>
/// The smooth surface of a mesh as OpenSubdiv, which many modelling programs build on, reckons it: bicubic B-spline
/// patches of 16 points where faces make a square grid, and up to three finer levels of them around every point where they
/// do not or a UV layer has a border. All sums are in single precision and in its order, so the points are the same as in
/// those programs to the last bit.
/// </summary>
/// <remarks>
/// The last bit counts because normals are made from the points: one that stands upright but for its last digits turns the
/// rays of <see cref="RayShade"/> by them.
/// </remarks>
internal sealed class PatchSurface
{
    private const int Depth = 3;

    private readonly CancellationToken _cancellation;
    private readonly PatchLevel[] _levels = new PatchLevel[Depth + 1];

    // How each point of a level comes from the mesh's own, and where it lies; made when first asked for.
    private readonly Share[]?[][] _shares = new Share[]?[Depth + 1][];
    private readonly Vector3?[][] _places = new Vector3?[Depth + 1][];
    private readonly PatchLevel.Refined?[] _refined = new PatchLevel.Refined?[Depth + 1];

    private PatchSurface(ReadOnlySpan<Vector3> points, PatchLevel mesh, CancellationToken cancellationToken)
    {
        _cancellation = cancellationToken;
        _levels[0] = mesh;
        for (int level = 0; level <= Depth; level++)
        {
            if (level > 0)
            {
                _refined[level] = _levels[level - 1].Refine(cancellationToken);
                _levels[level] = _refined[level]!.Level;
            }

            _shares[level] = new Share[]?[_levels[level].FaceAt.Length];
            _places[level] = new Vector3?[_levels[level].FaceAt.Length];
        }

        for (int i = 0; i < points.Length; i++)
            (_shares[0][i], _places[0][i]) = ([new Share(i, 1)], points[i]);
    }

    /// <summary>A place of a square that a level's points fall on: a corner, the middle of an edge, or its own middle.</summary>
    private enum Spot
    {
        Corner,
        Edge,
        Middle,
    }

    /// <summary>
    /// Where the points after one level lie on the surface: the old ones first, then one for each edge, then one for each
    /// face.
    /// </summary>
    /// <param name="graph">The faces.</param>
    /// <param name="points">The points of the mesh.</param>
    /// <param name="kinds">What becomes of each.</param>
    /// <param name="odd">The points where faces of some UV layer hang together beside a border of it.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public static Vector3[] AfterOneLevel(
        FaceGraph graph,
        ReadOnlySpan<Vector3> points,
        PointKind[] kinds,
        bool[] odd,
        CancellationToken cancellationToken
    )
    {
        PatchLevel mesh = PatchLevel.Of(graph, kinds, odd, cancellationToken);
        var surface = new PatchSurface(points, mesh, cancellationToken);
        var moved = new Vector3[points.Length + graph.EdgeEnds.Count + graph.Sizes.Length];
        points.CopyTo(moved);
        for (int point = 0; point < points.Length; point++)
        {
            Pause(point, cancellationToken);
            int face = mesh.FaceAt[point];
            if (face >= 0)
                moved[point] = surface.At(Spot.Corner, face, mesh.CornerOf(face, point));
        }

        for (int edge = 0; edge < graph.EdgeEnds.Count; edge++)
        {
            Pause(edge, cancellationToken);
            int face = mesh.Beside[edge].A;
            moved[points.Length + edge] = surface.At(Spot.Edge, face, mesh.EdgeOf(face, edge));
        }

        for (int face = 0; face < graph.Sizes.Length; face++)
        {
            Pause(face, cancellationToken);
            moved[points.Length + graph.EdgeEnds.Count + face] = surface.At(Spot.Middle, face, 0);
        }

        return moved;
    }

    private static void Pause(int done, CancellationToken cancellationToken)
    {
        if ((done & 0xFF) == 0)
            cancellationToken.ThrowIfCancellationRequested();
    }

    private Vector3 At(Spot spot, int face, int number)
    {
        PatchLevel mesh = _levels[0];
        if (!IsOdd(mesh, face))
            return OnPatch(0, face, spot, number);

        // One level on, every spot is the corner of a child: of the one that lies farthest along the face's two directions.
        int child = mesh.Children[face];
        int corner = number;
        if (mesh.Size(face) == 4)
        {
            (int which, corner) = (spot, number) switch
            {
                (Spot.Corner, _) => (number, number),
                (Spot.Edge, 0) => (1, 0),
                (Spot.Edge, 1) => (2, 1),
                (Spot.Edge, 2) => (2, 3),
                (Spot.Edge, _) => (3, 0),
                _ => (2, 0),
            };
            child += which;
        }
        else
        {
            child += number;
            corner = (int)spot;
        }

        for (int level = 1; ; level++)
        {
            if (level == Depth || !IsOdd(_levels[level], child))
                return OnCorner(level, child, corner);
            child = _levels[level].Children[child] + corner;
        }
    }

    private static bool IsOdd(PatchLevel level, int face) =>
        level.Size(face) != 4 || level.HasOdd(level.Points.AsSpan(level.First[face], 4));

    private Vector3 OnCorner(int level, int face, int corner)
    {
        PatchLevel own = _levels[level];
        int point = own.PointAt(face, corner);
        if (!own.IsIrregular(point))
            return OnPatch(level, face, Spot.Corner, corner);

        // No patch reaches such a point; its limit is known by itself (Halstead, Kass and DeRose).
        var shares = new Sum();
        if (own.Kinds[point] == PointKind.Fixed)
            return Place(level, point);
        if (own.Kinds[point] == PointKind.Border)
        {
            shares.Add(Shares(level, point), (float)(4.0 / 6));
            shares.Add(Shares(level, own.Other(own.Rim[point].A, point)), (float)(1.0 / 6));
            shares.Add(Shares(level, own.Other(own.Rim[point].B, point)), (float)(1.0 / 6));
            return Total(shares.ToArray());
        }

        int faces = own.FacesAt[point];
        double each = 1.0 / faces * (1.0 / (faces + 5));
        shares.Add(Shares(level, point), (float)(faces * (1.0 / (faces + 5))));
        foreach ((int around, int edge) in Ring(own, point))
        {
            shares.Add(Shares(level, own.Other(edge, point)), (float)(each * 4));
            shares.Add(Shares(level, own.PointAt(around, own.CornerOf(around, point) + 2)), (float)each);
        }

        return Total(shares.ToArray());
    }

    /// <summary>A place on the patch a square makes with the eight around it.</summary>
    private Vector3 OnPatch(int level, int face, Spot spot, int number)
    {
        PatchLevel own = _levels[level];
        Span<int> points = stackalloc int[16];
        points.Fill(-1);
        int borders = 0;
        for (int i = 0; i < 4; i++)
        {
            int corner = own.PointAt(face, i);
            points[Corners[i]] = corner;
            int edge = own.Edges[own.First[face] + i];
            if (own.IsBorder[edge])
            {
                borders |= 1 << i;
                continue;
            }

            int beside = own.Across(edge, face);
            int there = own.EdgeOf(beside, edge);
            points[Sides[i].A] = own.PointAt(beside, there + 2);
            points[Sides[i].B] = own.PointAt(beside, there + 3);
            if (own.Kinds[corner] != PointKind.Inside)
                continue;
            int next = own.Edges[own.First[beside] + ((there + 1) % 4)];
            int across = own.Across(next, beside);
            points[Opposite[i]] = own.PointAt(across, own.CornerOf(across, corner) + 2);
        }

        (float u, float v) = (spot, number) switch
        {
            (Spot.Corner, 0) => (0f, 0f),
            (Spot.Corner, 1) => (1f, 0f),
            (Spot.Corner, 2) => (1f, 1f),
            (Spot.Corner, _) => (0f, 1f),
            (Spot.Edge, 0) => (0.5f, 0f),
            (Spot.Edge, 1) => (1f, 0.5f),
            (Spot.Edge, 2) => (0.5f, 1f),
            (Spot.Edge, _) => (0f, 0.5f),
            _ => (0.5f, 0.5f),
        };
        Span<float> weights = stackalloc float[16];
        Weigh(u, v, borders, weights);
        Vector3 sum = default;
        for (int i = 0; i < 16; i++)
        {
            if (weights[i] != 0)
                sum += Place(level, points[i]) * weights[i];
        }

        return sum;
    }

    // Where in the four rows of a patch the square's own corners lie, the points beyond its sides, and those over its corners.
    private static ReadOnlySpan<int> Corners => [5, 6, 10, 9];

    private static readonly (int A, int B)[] Sides = [(1, 2), (7, 11), (14, 13), (8, 4)];

    private static ReadOnlySpan<int> Opposite => [0, 3, 15, 12];

    private static void Weigh(float u, float v, int borders, Span<float> weights)
    {
        Span<float> across = stackalloc float[4];
        Span<float> down = stackalloc float[4];
        Spline(u, across);
        Spline(v, down);
        for (int i = 0; i < 16; i++)
            weights[i] = across[i % 4] * down[i / 4];

        // Beyond a border lies the mirror of the row inside it: twice the border less that row.
        for (int side = 0; side < 4; side++)
        {
            if ((borders & (1 << side)) == 0)
                continue;
            (int first, int along, int inward) = side switch
            {
                0 => (0, 1, 4),
                1 => (3, 4, -1),
                2 => (12, 1, -4),
                _ => (0, 4, 1),
            };
            for (int i = 0; i < 4; i++)
            {
                int beyond = first + (i * along);
                weights[beyond + (2 * inward)] -= weights[beyond];
                weights[beyond + inward] += weights[beyond] * 2;
                weights[beyond] = 0;
            }
        }
    }

    /// <summary>The weights of the four points of a uniform cubic B-spline.</summary>
    private static void Spline(float t, Span<float> weights)
    {
        const float Sixth = (float)(1.0 / 6);
        float t2 = t * t;
        float t3 = t * t2;
        weights[0] = Sixth * (1 - (3 * (t - t2)) - t3);
        weights[1] = Sixth * (4 - (6 * t2) + (3 * t3));
        weights[2] = Sixth * (1 + (3 * (t + t2 - t3)));
        weights[3] = Sixth * t3;
    }

    private Vector3 Place(int level, int point) => _places[level][point] ??= Total(Shares(level, point));

    private Vector3 Total(Share[] shares)
    {
        Vector3 sum = default;
        foreach (Share share in shares)
            sum += _places[0][share.Point]!.Value * share.Weight;
        return sum;
    }

    private Share[] Shares(int level, int point) => _shares[level][point] ??= MakeShares(level, point);

    /// <summary>How a point follows from those of the level before, by the masks of Catmull and Clark.</summary>
    private Share[] MakeShares(int level, int point)
    {
        _cancellation.ThrowIfCancellationRequested();
        PatchLevel before = _levels[level - 1];
        (_, int[] points, int[] edges, int[] faces) = _refined[level]!;
        var shares = new Sum();
        if (point >= points.Length + edges.Length)
        {
            int face = faces[point - points.Length - edges.Length];
            for (int i = 0; i < before.Size(face); i++)
                shares.Add(Shares(level - 1, before.PointAt(face, i)), 1f / before.Size(face));
            return shares.ToArray();
        }

        if (point >= points.Length)
        {
            int edge = edges[point - points.Length];
            bool border = before.IsBorder[edge];
            shares.Add(Shares(level - 1, before.Ends[edge].A), border ? 0.5f : 0.25f);
            shares.Add(Shares(level - 1, before.Ends[edge].B), border ? 0.5f : 0.25f);
            if (border)
                return shares.ToArray();
            shares.Add(Shares(level, Middle(before.Beside[edge].A)), 0.25f);
            shares.Add(Shares(level, Middle(before.Beside[edge].B)), 0.25f);
            return shares.ToArray();
        }

        int old = points[point];
        if (before.Kinds[old] == PointKind.Fixed)
            return Shares(level - 1, old);
        if (before.Kinds[old] == PointKind.Border)
        {
            shares.Add(Shares(level - 1, before.Other(before.Rim[old].A, old)), 0.125f);
            shares.Add(Shares(level - 1, before.Other(before.Rim[old].B, old)), 0.125f);
            shares.Add(Shares(level - 1, old), 0.75f);
            return shares.ToArray();
        }

        float count = before.FacesAt[old];
        float each = 1 / (count * count);
        List<(int Face, int Edge)> ring = Ring(before, old);
        foreach ((int face, _) in ring)
            shares.Add(Shares(level, Middle(face)), each);
        foreach ((_, int edge) in ring)
            shares.Add(Shares(level - 1, before.Other(edge, old)), each);
        shares.Add(Shares(level - 1, old), (count - 2) / count);
        return shares.ToArray();

        // A child's corner after next is the middle of the face it comes from.
        int Middle(int face)
        {
            int child = before.Children[face];
            return _levels[level].PointAt(child, 2);
        }
    }

    /// <summary>The faces round an inside point, each with the edge it leaves the point by, from its first face on.</summary>
    private static List<(int Face, int Edge)> Ring(PatchLevel level, int point)
    {
        var ring = new List<(int Face, int Edge)>(level.FacesAt[point]);
        int face = level.FaceAt[point];
        for (int i = 0; i < level.FacesAt[point]; i++)
        {
            int corner = level.CornerOf(face, point);
            ring.Add((face, level.Edges[level.First[face] + corner]));
            int coming = level.Edges[level.First[face] + ((corner + level.Size(face) - 1) % level.Size(face))];
            face = level.Across(coming, face);
        }

        return ring;
    }

    /// <summary>How much of one of the mesh's own points another one takes.</summary>
    private readonly record struct Share(int Point, float Weight);

    /// <summary>Shares gathered in the order in which the points first appear.</summary>
    private sealed class Sum
    {
        // Fewer are found sooner one after the other.
        private const int Few = 24;

        private readonly List<Share> _shares = [];
        private Dictionary<int, int>? _numbers;

        public void Add(Share[] shares, float weight)
        {
            foreach (Share share in shares)
            {
                int known = Find(share.Point);
                float more = share.Weight * weight;
                if (known == _shares.Count)
                {
                    _numbers?.Add(share.Point, known);
                    _shares.Add(share with { Weight = more });
                }
                else
                    _shares[known] = share with { Weight = _shares[known].Weight + more };
            }
        }

        public Share[] ToArray() => [.. _shares];

        /// <summary>The place of a point's share, or the number of shares.</summary>
        private int Find(int point)
        {
            if (_shares.Count > Few)
            {
                _numbers ??= _shares.Select((share, i) => (share.Point, i)).ToDictionary(pair => pair.Point, pair => pair.i);
                return _numbers.TryGetValue(point, out int number) ? number : _shares.Count;
            }

            int known = 0;
            while (known < _shares.Count && _shares[known].Point != point)
                known++;
            return known;
        }
    }
}
