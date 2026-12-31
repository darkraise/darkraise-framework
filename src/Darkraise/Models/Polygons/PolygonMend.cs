using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Polygons;

/// <summary>
/// Makes a <see cref="PolygonMesh"/> whole: no edge of more than two faces, no point at which two surfaces only touch, no
/// small hole and no loose scrap.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class PolygonMend
{
    /// <summary>The most edges round a hole that may be asked for: the way to close one is looked for among all ways.</summary>
    public const int LargestHole = 64;

    // A rim whose cap would be larger than this share of its piece is no hole but the piece's outline.
    private const double Outline = 0.25;

    // How much the sides of a cap's triangles count beside their area; it keeps them from being needles on flat ground.
    private const double BySides = 0.01;

    // Where more open sides meet in a point no hole is looked for: every way through it would be held against every other.
    private const int MostRims = 256;

    // So many places of a patch, spread over it, tell whether it lies inside.
    private const int PatchSamples = 9;

    private readonly PolygonMesh _mesh;
    private readonly MendStep _step;
    private readonly CancellationToken _cancellation;
    private readonly List<Vector3> _places;

    // For each place the point of the mesh it was, whose weights it has.
    private readonly List<int> _origins;

    // Three of each a triangle: the corner of the mesh its values come from, and the point it stands on.
    private readonly List<int> _corners;
    private readonly List<int> _points;
    private readonly List<int> _faces;

    private PolygonMend(PolygonMesh mesh, MendStep step, CancellationToken cancellationToken)
    {
        (_mesh, _step, _cancellation) = (mesh, step, cancellationToken);
        _places = [.. mesh.Points.Span];
        _origins = [.. Enumerable.Range(0, mesh.Points.Length)];
        (_corners, _faces) = PolygonMesh.Triangles(mesh, cancellationToken);
        _points = [.. _corners.Select(corner => mesh.Corners.Span[corner])];
    }

    public static PolygonMesh Mend(PolygonMesh mesh, MendStep step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(step.Hole, LargestHole, nameof(step));
        PolygonMesh welded = PolygonWeld.Weld(mesh, new WeldStep(step.Share), cancellationToken);
        return new PolygonMend(welded, step, cancellationToken).Run();
    }

    private int Count => _faces.Count;

    private PolygonMesh Run()
    {
        CloseHoles();
        TakeFinsAndWalls();
        Separate();
        CloseHoles();
        TakeScraps();
        if (Count == 0)
            throw new Imaging.MalformedFileException("nothing is left: the mesh is all loose scraps");
        int[] sizes = new int[Count];
        Array.Fill(sizes, 3);
        return _mesh.Take(
            CollectionsMarshal.AsSpan(_corners),
            sizes,
            CollectionsMarshal.AsSpan(_faces),
            [.. _points],
            _places,
            _origins
        );
    }

    /// <summary>The sides of all triangles by their two points; a side is three times its triangle and its place there.</summary>
    private Dictionary<(int, int), List<int>> Edges()
    {
        var edges = new Dictionary<(int, int), List<int>>(_points.Count / 2);
        for (int side = 0; side < _points.Count; side++)
        {
            if ((side & 0xFFF) == 0)
                _cancellation.ThrowIfCancellationRequested();
            ref List<int>? sides = ref CollectionsMarshal.GetValueRefOrAddDefault(edges, EdgeOf(side), out _);
            (sides ??= new List<int>(2)).Add(side);
        }

        return edges;
    }

    private (int, int) EdgeOf(int side)
    {
        (int from, int to) = (_points[side], _points[Next(side)]);
        return from < to ? (from, to) : (to, from);
    }

    private static int Next(int side) => side % 3 == 2 ? side - 2 : side + 1;

    /// <summary>The triangles that hang together through edges of two faces: a number for each.</summary>
    private int[] Patches(Dictionary<(int, int), List<int>> edges, out int count)
    {
        var groups = new Groups(Count);
        foreach (List<int> sides in edges.Values)
        {
            if (sides.Count == 2)
                groups.Join(sides[0] / 3, sides[1] / 3);
        }

        return groups.Numbers(out count);
    }

    private double Area(int triangle)
    {
        Double3 a = new(_places[_points[triangle * 3]]);
        return Area(a, new(_places[_points[(triangle * 3) + 1]]), new(_places[_points[(triangle * 3) + 2]]));
    }

    private static double Area(Double3 a, Double3 b, Double3 c)
    {
        Double3 cross = Double3.Cross(b - a, c - a);
        return Math.Sqrt(Double3.Dot(cross, cross)) / 2;
    }

    private double[] Areas(int[] patchOf, int patches)
    {
        double[] areas = new double[patches];
        for (int t = 0; t < Count; t++)
            areas[patchOf[t]] += Area(t);
        return areas;
    }

    private void Keep(Func<int, bool> keep)
    {
        int left = 0;
        for (int t = 0; t < Count; t++)
        {
            if (!keep(t))
                continue;
            _faces[left] = _faces[t];
            for (int i = 0; i < 3; i++)
                (_corners[(left * 3) + i], _points[(left * 3) + i]) = (_corners[(t * 3) + i], _points[(t * 3) + i]);
            left++;
        }

        _faces.RemoveRange(left, _faces.Count - left);
        _corners.RemoveRange(left * 3, _corners.Count - (left * 3));
        _points.RemoveRange(left * 3, _points.Count - (left * 3));
    }

    /// <summary>
    /// Takes the patches that hang with one face at an edge of three faces or more and either end in the open or have the
    /// inside on both their sides, the smallest first and only as long as such an edge is left to them. The largest stays.
    /// </summary>
    private void TakeFinsAndWalls()
    {
        Dictionary<(int, int), List<int>> edges = Edges();
        if (!edges.Values.Any(sides => sides.Count > 2))
            return;
        int[] patchOf = Patches(edges, out int patches);
        double[] areas = Areas(patchOf, patches);
        bool[] open = new bool[patches];
        var shared = new Dictionary<int, List<(int, int)>>();
        var facesAt = new Dictionary<(int, int), int>();
        foreach (((int, int) edge, List<int> sides) in edges)
        {
            if (sides.Count == 1)
                open[patchOf[sides[0] / 3]] = true;
            if (sides.Count <= 2)
                continue;
            facesAt[edge] = sides.Count;
            // A body that touches itself or another there has two faces at the edge, a fin or a wall has one.
            foreach (IGrouping<int, int> own in sides.GroupBy(side => patchOf[side / 3]).Where(own => own.Count() == 1))
            {
                ref List<(int, int)>? at = ref CollectionsMarshal.GetValueRefOrAddDefault(shared, own.Key, out _);
                (at ??= []).Add(edge);
            }
        }

        Lazy<MeshSurfaceIndex> index = new(() =>
            MeshSurfaceIndex.Build(_places.ToArray(), _points.Select(point => (uint)point).ToArray())
        );
        ILookup<int, int> trianglesOf = Enumerable
            .Range(0, Count)
            .Where(t => shared.ContainsKey(patchOf[t]))
            .ToLookup(t => patchOf[t]);
        var gone = new HashSet<int>();
        int largest = Array.IndexOf(areas, areas.Max());
        foreach (int patch in shared.Keys.Where(patch => patch != largest).OrderBy(patch => areas[patch]).ThenBy(patch => patch))
        {
            _cancellation.ThrowIfCancellationRequested();
            if (!shared[patch].Any(edge => facesAt[edge] > 2))
                continue;
            if (!open[patch] && !IsInside([.. trianglesOf[patch]], patch, patchOf, index.Value))
                continue;
            gone.Add(patch);
            foreach ((int, int) edge in shared[patch])
                facesAt[edge]--;
        }

        if (gone.Count > 0)
            Keep(t => !gone.Contains(patchOf[t]));
    }

    /// <summary>Whether the rest of the mesh lies round both sides of a patch.</summary>
    private bool IsInside(int[] triangles, int patch, int[] patchOf, MeshSurfaceIndex index)
    {
        int inside = 0;
        int samples = Math.Min(PatchSamples, triangles.Length);
        (Vector3 low, Vector3 high) = _mesh.Bounds();
        float off = PolygonMeasures.OffFace(low, high);
        for (int i = 0; i < samples; i++)
        {
            int t = triangles[(int)((long)i * triangles.Length / samples)];
            Vector3 a = _places[_points[t * 3]];
            Vector3 b = _places[_points[(t * 3) + 1]];
            Vector3 c = _places[_points[(t * 3) + 2]];
            Vector3 normal = EditTools.SafeNormalize(Vector3.Cross(b - a, c - a));
            if (normal != Vector3.Zero && Odd(normal) && Odd(-normal))
                inside++;

            bool Odd(Vector3 way)
            {
                Vector3 from = ((a + b + c) / 3) + (way * off);
                bool odd = false;
                for (int hits = 0; hits < 64 && index.Raycast(from, way) is SurfaceHit hit; hits++)
                {
                    odd ^= patchOf[hit.Triangle] != patch;
                    from = hit.Position + (way * off);
                }

                return odd;
            }
        }

        return inside * 2 > samples;
    }

    /// <summary>
    /// Gives each surface points of its own where two only touch, at an edge or at a point. At an edge of more than two faces
    /// those that have the same body between them stay together.
    /// </summary>
    private void Separate()
    {
        int[] fanOf = Fans(Edges().Values, onlyPlain: false).Numbers(out int count);
        int[] pointOf = new int[count];
        Array.Fill(pointOf, -1);
        var taken = new HashSet<int>();
        for (int corner = 0; corner < _points.Count; corner++)
        {
            ref int point = ref pointOf[fanOf[corner]];
            if (point < 0)
            {
                point = _points[corner];
                if (!taken.Add(point))
                {
                    _places.Add(_places[point]);
                    _origins.Add(_origins[point]);
                    point = _places.Count - 1;
                }
            }

            _points[corner] = point;
        }
    }

    /// <summary>
    /// Pairs the faces round one edge. Two neighbours that both look away from what lies between them have a body there; where
    /// not all find a partner so, those are taken that both look into what lies between them.
    /// </summary>
    private List<(int, int)> Pairs(List<int> sides)
    {
        (int low, int high) = EdgeOf(sides[0]);
        Double3 axis = (new Double3(_places[high]) - new Double3(_places[low])).Unit();
        Double3 across = default;
        Double3 other = default;
        var around = new List<(double Angle, int Side, bool Forward)>();
        foreach (int side in sides)
        {
            Double3 out3 = new Double3(_places[_points[Next(Next(side))]]) - new Double3(_places[low]);
            out3 = (out3 - (axis * Double3.Dot(out3, axis))).Unit();
            if (around.Count == 0)
                (across, other) = (out3, Double3.Cross(axis, out3));
            around.Add((Math.Atan2(Double3.Dot(out3, other), Double3.Dot(out3, across)), side, _points[side] == low));
        }

        around = [.. around.OrderBy(face => face.Angle).ThenBy(face => face.Side)];
        List<(int, int)> bodies = Neighbours(around, bodyBetween: true);
        return bodies.Count * 2 == sides.Count ? bodies : Neighbours(around, bodyBetween: false);
    }

    /// <summary>
    /// Goes round the edge against the clock. A face that runs along the edge's way has its front at larger angles, one that
    /// runs back at smaller ones.
    /// </summary>
    private static List<(int, int)> Neighbours(List<(double Angle, int Side, bool Forward)> around, bool bodyBetween)
    {
        var pairs = new List<(int, int)>();
        bool[] used = new bool[around.Count];
        for (int i = 0; i < around.Count; i++)
        {
            int next = (i + 1) % around.Count;
            if (used[i] || used[next] || around[i].Forward == bodyBetween || around[next].Forward != bodyBetween)
                continue;
            used[i] = used[next] = true;
            pairs.Add((around[i].Side, around[next].Side));
        }

        return pairs;
    }

    /// <summary>Takes the pieces of few faces that still end in the open.</summary>
    private void TakeScraps()
    {
        Dictionary<(int, int), List<int>> edges = Edges();
        int[] pieceOf = Patches(edges, out int pieces);
        int[] faces = new int[pieces];
        foreach (int piece in pieceOf)
            faces[piece]++;
        bool[] open = new bool[pieces];
        foreach (List<int> sides in edges.Values)
        {
            if (sides.Count == 1)
                open[pieceOf[sides[0] / 3]] = true;
        }

        if (Enumerable.Range(0, pieces).Any(IsScrap))
            Keep(t => !IsScrap(pieceOf[t]));

        bool IsScrap(int piece) => open[piece] && faces[piece] <= _step.Piece;
    }

    /// <summary>Closes every rim of few edges that goes round once, unless it is the outline of a sheet.</summary>
    private void CloseHoles()
    {
        if (_step.Hole < 3)
            return;
        Dictionary<(int, int), List<int>> edges = Edges();
        var rim = new Dictionary<int, List<int>>();
        foreach (((int from, int to), List<int> sides) in edges)
        {
            if (sides.Count != 1)
                continue;
            Add(from, sides[0]);
            Add(to, sides[0]);
        }

        if (rim.Count == 0)
            return;
        int[] pieceOf = Patches(edges, out int pieces);
        double[] areas = Areas(pieceOf, pieces);
        int[] fanOf = Fans(edges.Values, onlyPlain: true).Numbers(out _);
        var seen = new HashSet<int>();
        foreach (int start in rim.Values.SelectMany(sides => sides).Distinct().Order().ToArray())
        {
            _cancellation.ThrowIfCancellationRequested();
            if (seen.Contains(start) || Loop(start, rim, fanOf, seen) is not List<int> sides)
                continue;
            Close(sides, edges, areas[pieceOf[sides[0] / 3]]);
        }

        void Add(int point, int side)
        {
            ref List<int>? own = ref CollectionsMarshal.GetValueRefOrAddDefault(rim, point, out _);
            (own ??= new List<int>(2)).Add(side);
        }
    }

    /// <summary>
    /// The sides of a rim in their order, or null when it has too many, does not come back or passes a point twice. Where two
    /// holes meet in one point the way goes on along the same hole, which is on to the next fan of faces there.
    /// </summary>
    private List<int>? Loop(int start, Dictionary<int, List<int>> rim, int[] fanOf, HashSet<int> seen)
    {
        var loop = new List<int>();
        var passed = new HashSet<int>();
        int side = start;
        int point = _points[Next(start)];
        while (true)
        {
            seen.Add(side);
            loop.Add(side);
            if (!passed.Add(point) || loop.Count > _step.Hole)
                return null;
            if (point == _points[start])
                return loop.Count >= 3 ? loop : null;
            int next = Following(side, point, rim[point], fanOf);
            if (next < 0)
                return null;
            side = next;
            point = _points[side] == point ? _points[Next(side)] : _points[side];
        }
    }

    private int Following(int side, int point, List<int> here, int[] fanOf)
    {
        if (here.Count == 2)
            return here[0] == side ? here[1] : here[0];
        if (here.Count > MostRims)
            return -1;
        int fan = fanOf[_points[side] == point ? side : Next(side)];
        Double3 back = Way(side);
        return here.Where(other => _points[other] == point && fanOf[other] != fan)
            .OrderByDescending(other => Double3.Dot(back, Way(other)))
            .ThenBy(other => other)
            .FirstOrDefault(-1);

        Double3 Way(int of) =>
            (new Double3(_places[_points[of] == point ? _points[Next(of)] : _points[of]]) - new Double3(_places[point])).Unit();
    }

    /// <summary>The corners that hang together round their point: those of faces that share an edge there.</summary>
    /// <param name="edges">The sides at each edge.</param>
    /// <param name="onlyPlain">Whether edges of more than two faces join none.</param>
    private Groups Fans(IEnumerable<List<int>> edges, bool onlyPlain)
    {
        var fans = new Groups(_points.Count);
        foreach (List<int> sides in edges)
        {
            if (sides.Count == 2)
                Link(sides[0], sides[1]);
            else if (sides.Count > 2 && !onlyPlain)
                Pairs(sides).ForEach(pair => Link(pair.Item1, pair.Item2));
        }

        return fans;

        void Link(int one, int other)
        {
            bool same = _points[one] == _points[other];
            fans.Join(one, same ? other : Next(other));
            fans.Join(Next(one), same ? Next(other) : other);
        }
    }

    /// <summary>
    /// Closes one hole with the triangles that together have the least surface and the shortest sides, none of which lies on an
    /// edge that is there already. Where no such way is found it stays open.
    /// </summary>
    private void Close(List<int> loop, Dictionary<(int, int), List<int>> edges, double area)
    {
        int n = loop.Count;
        // The corner each point of the rim takes its values from. The cap runs against its first side.
        int[] corner = new int[n];
        for (int i = 0; i < n; i++)
        {
            int shared = PointBefore(i);
            corner[i] = _points[loop[i]] == shared ? loop[i] : Next(loop[i]);
        }

        bool against = _points[loop[0]] == _points[corner[0]];
        Double3[] at = [.. corner.Select(c => new Double3(_places[_points[c]]))];
        double[,] cost = new double[n, n];
        int[,] by = new int[n, n];
        for (int width = 2; width < n; width++)
        {
            for (int i = 0; i + width < n; i++)
            {
                int k = i + width;
                cost[i, k] = double.PositiveInfinity;
                if (width < n - 1 && edges.ContainsKey(Edge(i, k)))
                    continue;
                for (int j = i + 1; j < k; j++)
                {
                    double all = cost[i, j] + cost[j, k] + Cost(at[i], at[j], at[k]);
                    if (all < cost[i, k])
                        (cost[i, k], by[i, k]) = (all, j);
                }
            }
        }

        if (double.IsPositiveInfinity(cost[0, n - 1]))
            return;
        var cap = new List<(int, int, int)>();
        Collect(0, n - 1);
        if (cap.Sum(t => Area(at[t.Item1], at[t.Item2], at[t.Item3])) > Outline * area)
            return;
        int face = _faces[loop[0] / 3];
        foreach ((int i, int j, int k) in cap)
        {
            int first = _points.Count;
            foreach (int c in against ? [corner[k], corner[j], corner[i]] : (ReadOnlySpan<int>)[corner[i], corner[j], corner[k]])
            {
                _corners.Add(_corners[c]);
                _points.Add(_points[c]);
            }

            _faces.Add(face);
            for (int side = first; side < first + 3; side++)
            {
                ref List<int>? sides = ref CollectionsMarshal.GetValueRefOrAddDefault(edges, EdgeOf(side), out _);
                (sides ??= new List<int>(2)).Add(side);
            }
        }

        // The point where side i begins, going round.
        int PointBefore(int i)
        {
            (int a, int b) = (_points[loop[i]], _points[Next(loop[i])]);
            int before = loop[(i + n - 1) % n];
            return _points[before] == a || _points[Next(before)] == a ? a : b;
        }

        (int, int) Edge(int i, int k)
        {
            (int a, int b) = (_points[corner[i]], _points[corner[k]]);
            return a < b ? (a, b) : (b, a);
        }

        void Collect(int i, int k)
        {
            if (k - i < 2)
                return;
            int j = by[i, k];
            Collect(i, j);
            cap.Add((i, j, k));
            Collect(j, k);
        }
    }

    private static double Cost(Double3 a, Double3 b, Double3 c) =>
        Area(a, b, c) + (BySides * (Double3.Dot(b - a, b - a) + Double3.Dot(c - b, c - b) + Double3.Dot(a - c, a - c)));
}

/// <summary>Numbers that are joined to groups.</summary>
internal sealed class Groups(int count)
{
    private readonly int[] _parent = [.. Enumerable.Range(0, count)];

    public void Join(int one, int other) => _parent[Root(one)] = Root(other);

    /// <summary>The group of each number, counted in the order in which their first ones stand.</summary>
    public int[] Numbers(out int groups)
    {
        int[] of = new int[_parent.Length];
        int[] number = new int[_parent.Length];
        groups = 0;
        for (int i = 0; i < of.Length; i++)
        {
            int root = Root(i);
            if (number[root] == 0)
                number[root] = ++groups;
            of[i] = number[root] - 1;
        }

        return of;
    }

    private int Root(int i)
    {
        while (_parent[i] != i)
            i = _parent[i] = _parent[_parent[i]];
        return i;
    }
}
